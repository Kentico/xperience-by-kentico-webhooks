using System.Diagnostics;
using System.Text;

using Kentico.Xperience.Labs.Webhooks.Admin.Components;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Logging;
using Kentico.Xperience.Labs.Webhooks.Admin.Outgoing;
using Kentico.Xperience.Labs.Webhooks.Admin.Transport;

using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Incoming.Pipeline;

/// <summary>
/// Handles one call to <c>POST /webhooks/in/{webhookGuid}</c>. Cheap checks run first, so a caller without the
/// credential costs little: webhook exists and is enabled here (404), IP allowlist (403), checks without the body
/// (401; API key webhooks are authenticated here, Standard Webhooks need the three headers and a timestamp in the window),
/// declared size (413), client address limit for unauthenticated calls (429), body read with a size limit (413) and a
/// deadline (408), signature (401), per-webhook rate limit of authenticated calls (429). Then the message ID is claimed
/// (200 Duplicate, 409 in progress) and the call is processed inline or queued (202).
/// </summary>
/// <remarks>
/// Calls rejected before authentication get a summary call log row (no headers or body), at most one per webhook and
/// reason per minute (<see cref="IncomingRejectLogThrottle"/>), and do not change the webhook's last call.
/// </remarks>
internal sealed class IncomingWebhookRequestHandler(
    IIncomingWebhookCache webhooks,
    IIncomingWebhookRateLimiter rateLimiter,
    IIncomingClientRateLimiter clientRateLimiter,
    IIncomingWebhookStore store,
    IncomingWebhookInFlight inFlight,
    IncomingRejectLogThrottle rejectLog,
    IWebhookComponentRegistry registry,
    IIncomingWebhookProcessorRunner runner,
    IIncomingPayloadStore payloads,
    IWebhookInbox inbox,
    IWebhookCallLogWriter callLog,
    IOptionsMonitor<KenticoLabsWebhooksOptions> options,
    IWebhooksEventLogger logger,
    TimeProvider timeProvider)
{
    /// <summary>
    /// Added to the processor timeout: a claim still <see cref="WebhookCallStatus.Processing"/> after that is from an
    /// instance that stopped mid-call, and a new call with the message ID takes it over.
    /// </summary>
    internal static readonly TimeSpan StaleClaimMargin = TimeSpan.FromMinutes(5);

    public async Task<IncomingWebhookResponse> HandleAsync(IncomingWebhookRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        long started = Stopwatch.GetTimestamp();
        var webhook = webhooks.Find(request.WebhookGuid);
        if (webhook is null)
        {
            // Unknown GUID: nothing to log against, no detail for the caller.
            return new IncomingWebhookResponse(404);
        }

        var call = new Call(request, webhook, started);
        try
        {
            var response = await HandleKnownAsync(call, cancellationToken);
            return response;
        }
        catch (OperationCanceledException ex) when (cancellationToken.IsCancellationRequested)
        {
            call.StillRunning ??= (ex as IncomingProcessorAbortedException)?.StillRunning;
            call.Status = WebhookCallStatus.Failed;
            call.Error = "The sender closed the connection before the call was handled.";
            call.Response = IncomingWebhookChecks.ErrorResponse(499, "Request aborted.");
            throw;
        }
        catch (Exception ex)
        {
            logger.LogException("INCOMING_FAILED", ex, $"Unexpected error handling a call to incoming webhook '{webhook.CodeName}'.");
            call.Status = WebhookCallStatus.Failed;
            call.Error = $"{ex.GetType().Name}: {ex.Message}";
            call.Response = IncomingWebhookChecks.ErrorResponse(500, "Processing failed.");
            return call.Response;
        }
        finally
        {
            // Row first: a duplicate on this instance then finds the final status, not the claim.
            try
            {
                Finish(call);
            }
            finally
            {
                ReleaseInFlight(call);
            }
        }
    }

    private async Task<IncomingWebhookResponse> HandleKnownAsync(Call call, CancellationToken cancellationToken)
    {
        var request = call.Request;
        var webhook = call.Webhook;
        var incoming = options.CurrentValue.Incoming;

        // Shown on rejected rows too, so a sender's failed message can be found in the call log.
        string? senderId = IncomingWebhookChecks.ResolveMessageId(webhook.AuthType, request.Headers, incoming.DeliveryIdHeaders);
        call.MessageId = senderId;

        if (!webhook.EnabledHere)
        {
            // Same empty 404 as an unknown webhook.
            return call.Reject(WebhookCallStatus.Rejected, new IncomingWebhookResponse(404), "The webhook is disabled in this environment.");
        }

        if (!IncomingWebhookChecks.IsAddressAllowed(webhook, request.RemoteIpAddress))
        {
            return call.Reject(
                WebhookCallStatus.Rejected,
                IncomingWebhookChecks.ErrorResponse(403, "Forbidden."),
                webhook.IpAllowlist is null
                    ? "The webhook's IP allowlist is invalid, so every address is refused."
                    : $"Client address {request.RemoteIpAddress?.ToString() ?? "(unknown)"} is not in the IP allowlist.");
        }

        var now = timeProvider.GetUtcNow();
        var localNow = timeProvider.GetLocalNow().DateTime;
        var headerCheck = IncomingWebhookChecks.CheckHeaders(webhook, request.Headers, now, localNow, incoming.TimestampTolerance);
        if (!headerCheck.Succeeded)
        {
            return call.Reject(WebhookCallStatus.Rejected, IncomingWebhookChecks.ErrorResponse(401, "Authentication failed."), headerCheck.Error, $"401 {headerCheck.Error}");
        }
        if (webhook.AuthType == WebhookAuthType.ApiKey)
        {
            call.Authenticated = true;
            if (CheckWebhookRateLimit(call, incoming) is { } limited)
            {
                return limited;
            }
        }

        int maxBytes = webhook.EffectiveMaxPayloadBytes(incoming);
        if (request.ContentLength > maxBytes)
        {
            return call.Reject(WebhookCallStatus.Rejected, IncomingWebhookChecks.ErrorResponse(413, "Payload too large."), $"Content-Length {request.ContentLength} exceeds the limit of {maxBytes} bytes.");
        }

        IncomingClientPermit? permit = null;
        int clientLimit = incoming.UnauthenticatedRateLimitPerMinute;
        if (!call.Authenticated && clientLimit > 0)
        {
            if (!clientRateLimiter.TryAcquire(request.RemoteIpAddress, clientLimit, out var acquired, out var clientRetryAfter))
            {
                return call.Reject(
                    WebhookCallStatus.RateLimited,
                    IncomingWebhookChecks.ErrorResponse(429, "Too many requests.") with { RetryAfter = clientRetryAfter },
                    $"More than {clientLimit} unauthenticated calls per minute from client address {request.RemoteIpAddress?.ToString() ?? "(unknown)"}.");
            }
            permit = acquired;
        }

        var (body, readRejection) = await ReadBodyAsync(call, maxBytes, incoming.BodyReadTimeout, cancellationToken);
        if (readRejection is not null)
        {
            return readRejection;
        }
        call.Body = body;

        if (!call.Authenticated)
        {
            var auth = IncomingWebhookChecks.Authenticate(webhook, request.Headers, body, now, localNow, incoming.TimestampTolerance);
            if (!auth.Succeeded)
            {
                return call.Reject(WebhookCallStatus.Rejected, IncomingWebhookChecks.ErrorResponse(401, "Authentication failed."), auth.Error, $"401 {auth.Error}");
            }

            if (permit is { } given)
            {
                clientRateLimiter.Release(given);
            }
            call.Authenticated = true;
            if (CheckWebhookRateLimit(call, incoming) is { } limited)
            {
                return limited;
            }
        }

        // Duplicate detection. Without a sender message ID every call is processed under a new ID.
        call.MessageId = senderId ?? WebhookEnvelope.NewMessageId();
        if (senderId is not null && ClaimMessageId(call, senderId, incoming) is { } duplicate)
        {
            return duplicate;
        }

        if (registry.FindIncomingProcessor(webhook.ProcessorCodeName) is null)
        {
            return call.Reject(
                WebhookCallStatus.Failed,
                IncomingWebhookChecks.ErrorResponse(503, "The webhook cannot process calls right now. Retry later."),
                $"No processor is registered with code name '{webhook.ProcessorCodeName}'.");
        }

        var context = new IncomingWebhookContext(
            webhook.Reference,
            call.MessageId,
            IncomingWebhookChecks.ResolveTimestamp(request.Headers, now),
            IncomingWebhookChecks.ProcessorHeaders(request.Headers, webhook),
            body,
            request.ContentType,
            webhook.SettingsJson,
            isQueued: webhook.ProcessingMode == WebhookProcessingMode.Queued,
            attemptNumber: 1);

        return webhook.ProcessingMode == WebhookProcessingMode.Inline
            ? await ProcessInlineAsync(call, context, cancellationToken)
            : await EnqueueAsync(call, context, now, cancellationToken);
    }

    /// <summary>
    /// Reads the body within the size limit and the read deadline; the rejection response when that fails.
    /// </summary>
    private async Task<(byte[] Body, IncomingWebhookResponse? Rejection)> ReadBodyAsync(Call call, int maxBytes, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var deadline = new CancellationTokenSource(timeout, timeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);

        byte[]? body;
        try
        {
            body = await call.Request.ReadBodyAsync(maxBytes, linked.Token);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return ([], call.Reject(
                WebhookCallStatus.Rejected,
                IncomingWebhookChecks.ErrorResponse(408, "The request body was not received in time."),
                $"The body was not received within {timeout.TotalSeconds:0.#} seconds."));
        }
        catch (IOException ex) when (!cancellationToken.IsCancellationRequested)
        {
            // Includes Kestrel's BadHttpRequestException (minimum data rate, truncated body).
            return ([], call.Reject(WebhookCallStatus.Rejected, IncomingWebhookChecks.ErrorResponse(400, "The request body could not be read."), $"The body could not be read: {ex.Message}"));
        }

        return body is null
            ? ([], call.Reject(WebhookCallStatus.Rejected, IncomingWebhookChecks.ErrorResponse(413, "Payload too large."), $"The body exceeds the limit of {maxBytes} bytes."))
            : (body, null);
    }

    private IncomingWebhookResponse? CheckWebhookRateLimit(Call call, WebhookIncomingOptions incoming)
    {
        int limit = call.Webhook.EffectiveRateLimit(incoming);
        if (rateLimiter.TryAcquire(call.Webhook.Guid, limit, out var retryAfter))
        {
            return null;
        }

        call.Summary = true;
        return call.Reject(
            WebhookCallStatus.RateLimited,
            IncomingWebhookChecks.ErrorResponse(429, "Too many requests.") with { RetryAfter = retryAfter },
            $"Rate limit of {limit} requests per minute reached.");
    }

    /// <summary>
    /// Claims the sender's message ID: on this instance first (no database round trip for a concurrent duplicate),
    /// then in the database (atomic across instances). The duplicate response when the claim fails.
    /// </summary>
    private IncomingWebhookResponse? ClaimMessageId(Call call, string messageId, WebhookIncomingOptions incoming)
    {
        var webhook = call.Webhook;
        if (!inFlight.TryStart(webhook.Id, messageId))
        {
            return call.Reject(WebhookCallStatus.Duplicate, IncomingWebhookChecks.ErrorResponse(409, "The message is being processed."), "A call with the same message ID is being processed.");
        }
        call.InFlight = true;

        var now = timeProvider.GetLocalNow().DateTime;
        var claim = store.TryClaim(webhook, messageId, call.Request.Url, now, now - (incoming.ProcessorTimeout + StaleClaimMargin));
        switch (claim.Result)
        {
            case IncomingClaimResult.Claimed:
                call.ClaimId = claim.CallLogId;
                return null;
            case IncomingClaimResult.Accepted:
                call.Summary = true;
                return call.Reject(WebhookCallStatus.Duplicate, IncomingWebhookChecks.DuplicateResponse(messageId), null);
            case IncomingClaimResult.InProgress:
            default:
                return call.Reject(WebhookCallStatus.Duplicate, IncomingWebhookChecks.ErrorResponse(409, "The message is being processed."), "A call with the same message ID is being processed.");
        }
    }

    private async Task<IncomingWebhookResponse> ProcessInlineAsync(Call call, IncomingWebhookContext context, CancellationToken cancellationToken)
    {
        call.AttemptNumber = 1;
        var outcome = await runner.RunAsync(call.Webhook, context, cancellationToken);
        call.StillRunning = outcome.StillRunning;
        var (response, status, error) = IncomingWebhookChecks.MapInlineOutcome(outcome);

        call.Status = status;
        call.Error = error;
        call.Response = response;
        return response;
    }

    private async Task<IncomingWebhookResponse> EnqueueAsync(Call call, IncomingWebhookContext context, DateTimeOffset now, CancellationToken cancellationToken)
    {
        try
        {
            string message = await payloads.CreateMessageAsync(call.Webhook, context, now, cancellationToken);
            await inbox.EnqueueAsync([message], null, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogException("INCOMING_ENQUEUE_FAILED", ex, $"Could not queue message '{call.MessageId}' of incoming webhook '{call.Webhook.CodeName}'.");
            return call.Reject(WebhookCallStatus.Failed, IncomingWebhookChecks.ErrorResponse(503, "The call could not be queued. Retry later."), $"Could not queue the call: {ex.Message}");
        }

        call.Status = WebhookCallStatus.Succeeded;
        call.Response = IncomingWebhookChecks.AcceptedResponse(call.MessageId!);
        return call.Response;
    }

    /// <summary>
    /// Frees the message ID on this instance; when a timed-out processor is still running, only once it ends.
    /// </summary>
    private void ReleaseInFlight(Call call)
    {
        if (!call.InFlight)
        {
            return;
        }

        int webhookId = call.Webhook.Id;
        string messageId = call.MessageId!;
        if (call.StillRunning is { IsCompleted: false } running)
        {
            _ = running.ContinueWith(_ => inFlight.Finish(webhookId, messageId), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
        else
        {
            inFlight.Finish(webhookId, messageId);
        }
    }

    private void Finish(Call call)
    {
        var response = call.Response ?? new IncomingWebhookResponse(500);
        if (!call.Authenticated)
        {
            FinishUnauthenticated(call, response);
            return;
        }

        var request = call.Request;
        var webhook = call.Webhook;
        int written = callLog.Write(new WebhookCallLogEntry
        {
            Direction = WebhookCallDirection.Incoming,
            WebhookId = webhook.Id,
            WebhookGuid = webhook.Guid,
            Status = call.Status,
            MessageId = call.MessageId,
            AttemptNumber = call.AttemptNumber,
            HttpStatusCode = response.StatusCode,
            DurationMs = Duration(call),
            RequestMethod = request.Method,
            RequestUrl = request.Url,
            RequestHeaders = RedactCredentials(request.Headers, webhook),
            RequestBody = call.Body,
            RequestContentType = request.ContentType,
            ResponseBody = response.Body is null ? ReadOnlyMemory<byte>.Empty : Encoding.UTF8.GetBytes(response.Body),
            ResponseContentType = response.ContentType,
            Error = call.Error,
            IncludeDetails = call.Summary ? false : null,
            CallLogId = call.ClaimId,
        });

        // The full row could not be written: still end the claim (Succeeded keeps the message ID taken).
        if (call.ClaimId is { } claimId && written == 0)
        {
            store.FinishClaim(claimId, call.Status);
        }

        store.UpdateLastCall(webhook.Id, timeProvider.GetLocalNow().DateTime, call.Status);
    }

    /// <summary>
    /// A call rejected before authentication: a throttled summary row (no headers or body: anyone who knows the URL can
    /// send them), and the webhook's last call stays unchanged.
    /// </summary>
    private void FinishUnauthenticated(Call call, IncomingWebhookResponse response)
    {
        string reason = call.RejectReason ?? $"{call.Status}:{response.StatusCode}";
        if (!rejectLog.ShouldLog(call.Webhook.Id, reason, out int suppressed))
        {
            return;
        }

        string? error = suppressed > 0
            ? $"{call.Error} {suppressed} more calls rejected for the same reason since the previous row were not logged."
            : call.Error;

        callLog.Write(new WebhookCallLogEntry
        {
            Direction = WebhookCallDirection.Incoming,
            WebhookId = call.Webhook.Id,
            WebhookGuid = call.Webhook.Guid,
            Status = call.Status,
            MessageId = call.MessageId,
            HttpStatusCode = response.StatusCode,
            DurationMs = Duration(call),
            RequestMethod = call.Request.Method,
            RequestUrl = call.Request.Url,
            Error = error,
            IncludeDetails = false,
        });
    }

    private static int Duration(Call call) => (int)Math.Min(int.MaxValue, Stopwatch.GetElapsedTime(call.Started).TotalMilliseconds);

    /// <summary>
    /// The API key header is redacted whatever its name (the fixed list in <see cref="WebhookCallLogRedactor"/> covers the rest).
    /// </summary>
    internal static IEnumerable<KeyValuePair<string, string>> RedactCredentials(IReadOnlyDictionary<string, string> headers, IncomingWebhookDefinition webhook) =>
        headers.Select(h => string.Equals(h.Key, webhook.ApiKeyHeaderName, StringComparison.OrdinalIgnoreCase)
            ? new KeyValuePair<string, string>(h.Key, WebhookCallLogRedactor.REDACTED)
            : h);

    private sealed class Call(IncomingWebhookRequest request, IncomingWebhookDefinition webhook, long started)
    {
        public IncomingWebhookRequest Request { get; } = request;

        public IncomingWebhookDefinition Webhook { get; } = webhook;

        public long Started { get; } = started;

        public ReadOnlyMemory<byte> Body { get; set; }

        public string? MessageId { get; set; }

        /// <summary>
        /// The sender passed authentication (API key or signature). Until then the call log gets throttled summary rows only.
        /// </summary>
        public bool Authenticated { get; set; }

        public bool InFlight { get; set; }

        /// <summary>
        /// The call log row that claims the message ID (written when the call ends).
        /// </summary>
        public int? ClaimId { get; set; }

        /// <summary>
        /// A timed-out processor that has not ended yet.
        /// </summary>
        public Task? StillRunning { get; set; }

        public int? AttemptNumber { get; set; }

        public WebhookCallStatus Status { get; set; } = WebhookCallStatus.Failed;

        public string? Error { get; set; }

        /// <summary>
        /// Groups unauthenticated rejections for <see cref="IncomingRejectLogThrottle"/>; default status and HTTP code.
        /// </summary>
        public string? RejectReason { get; set; }

        public IncomingWebhookResponse? Response { get; set; }

        /// <summary>
        /// Log a summary row only (rate-limited and duplicate calls).
        /// </summary>
        public bool Summary { get; set; }

        public IncomingWebhookResponse Reject(WebhookCallStatus status, IncomingWebhookResponse response, string? error, string? reason = null)
        {
            Status = status;
            Response = response;
            Error = error;
            RejectReason = reason;
            return response;
        }
    }
}
