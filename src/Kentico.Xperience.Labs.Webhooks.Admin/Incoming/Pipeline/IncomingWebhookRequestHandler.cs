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
/// Handles one call to <c>POST /webhooks/in/{webhookGuid}</c>. Checks in order: webhook exists and is enabled here (404),
/// payload size (413), rate limit (429), authentication (401), IP allowlist (403); then duplicate detection (200 Duplicate),
/// then inline processing or the inbox queue (202). Every call of an existing webhook writes a call log row.
/// </summary>
internal sealed class IncomingWebhookRequestHandler(
    IIncomingWebhookCache webhooks,
    IIncomingWebhookRateLimiter rateLimiter,
    IIncomingWebhookStore store,
    IncomingWebhookInFlight inFlight,
    IWebhookComponentRegistry registry,
    IIncomingWebhookProcessorRunner runner,
    IIncomingPayloadStore payloads,
    IWebhookInbox inbox,
    IWebhookCallLogWriter callLog,
    IOptionsMonitor<KenticoLabsWebhooksOptions> options,
    IWebhooksEventLogger logger,
    TimeProvider timeProvider)
{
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
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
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
            if (call.InFlight)
            {
                inFlight.Finish(webhook.Id, call.MessageId!);
            }
            Finish(call);
        }
    }

    private async Task<IncomingWebhookResponse> HandleKnownAsync(Call call, CancellationToken cancellationToken)
    {
        var request = call.Request;
        var webhook = call.Webhook;
        var incoming = options.CurrentValue.Incoming;

        if (!webhook.EnabledHere)
        {
            return call.Reject(WebhookCallStatus.Rejected, new IncomingWebhookResponse(404), "The webhook is disabled in this environment.");
        }

        int maxBytes = webhook.EffectiveMaxPayloadBytes(incoming);
        if (request.ContentLength > maxBytes)
        {
            return call.Reject(WebhookCallStatus.Rejected, IncomingWebhookChecks.ErrorResponse(413, "Payload too large."), $"Content-Length {request.ContentLength} exceeds the limit of {maxBytes} bytes.");
        }

        if (!rateLimiter.TryAcquire(webhook.Guid, webhook.EffectiveRateLimit(incoming), out var retryAfter))
        {
            call.Summary = true;
            return call.Reject(
                WebhookCallStatus.RateLimited,
                IncomingWebhookChecks.ErrorResponse(429, "Too many requests.") with { RetryAfter = retryAfter },
                $"Rate limit of {webhook.EffectiveRateLimit(incoming)} requests per minute reached.");
        }

        byte[]? body = await request.ReadBodyAsync(maxBytes, cancellationToken);
        if (body is null)
        {
            return call.Reject(WebhookCallStatus.Rejected, IncomingWebhookChecks.ErrorResponse(413, "Payload too large."), $"The body exceeds the limit of {maxBytes} bytes.");
        }
        call.Body = body;

        // Shown on rejected rows too, so a sender's failed message can be found in the call log.
        string? senderId = IncomingWebhookChecks.ResolveMessageId(webhook.AuthType, request.Headers, incoming.DeliveryIdHeaders);
        call.MessageId = senderId;

        var now = timeProvider.GetUtcNow();
        var auth = IncomingWebhookChecks.Authenticate(webhook, request.Headers, body, now, timeProvider.GetLocalNow().DateTime, incoming.TimestampTolerance);
        if (!auth.Succeeded)
        {
            return call.Reject(WebhookCallStatus.Rejected, IncomingWebhookChecks.ErrorResponse(401, "Authentication failed."), auth.Error);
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

        // Duplicate detection. Without a sender message ID every call is processed under a new ID.
        call.MessageId = senderId ?? WebhookEnvelope.NewMessageId();
        if (senderId is not null)
        {
            if (!inFlight.TryStart(webhook.Id, senderId))
            {
                return call.Reject(WebhookCallStatus.Duplicate, IncomingWebhookChecks.ErrorResponse(409, "The message is being processed."), "A call with the same message ID is being processed.");
            }
            call.InFlight = true;

            if (store.IsAccepted(webhook.Id, senderId))
            {
                call.Summary = true;
                return call.Reject(WebhookCallStatus.Duplicate, IncomingWebhookChecks.DuplicateResponse(senderId), null);
            }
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
            request.Headers,
            body,
            request.ContentType,
            webhook.SettingsJson,
            isQueued: webhook.ProcessingMode == WebhookProcessingMode.Queued,
            attemptNumber: 1);

        return webhook.ProcessingMode == WebhookProcessingMode.Inline
            ? await ProcessInlineAsync(call, context, cancellationToken)
            : await EnqueueAsync(call, context, now, cancellationToken);
    }

    private async Task<IncomingWebhookResponse> ProcessInlineAsync(Call call, IncomingWebhookContext context, CancellationToken cancellationToken)
    {
        call.AttemptNumber = 1;
        var outcome = await runner.RunAsync(call.Webhook, context, cancellationToken);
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

    private void Finish(Call call)
    {
        var response = call.Response ?? new IncomingWebhookResponse(500);
        var request = call.Request;
        var webhook = call.Webhook;

        callLog.Write(new WebhookCallLogEntry
        {
            Direction = WebhookCallDirection.Incoming,
            WebhookId = webhook.Id,
            WebhookGuid = webhook.Guid,
            Status = call.Status,
            MessageId = call.MessageId,
            AttemptNumber = call.AttemptNumber,
            HttpStatusCode = response.StatusCode,
            DurationMs = (int)Math.Min(int.MaxValue, Stopwatch.GetElapsedTime(call.Started).TotalMilliseconds),
            RequestMethod = request.Method,
            RequestUrl = request.Url,
            RequestHeaders = RedactCredentials(request.Headers, webhook),
            RequestBody = call.Body,
            RequestContentType = request.ContentType,
            ResponseBody = response.Body is null ? ReadOnlyMemory<byte>.Empty : Encoding.UTF8.GetBytes(response.Body),
            ResponseContentType = response.ContentType,
            Error = call.Error,
            IncludeDetails = call.Summary ? false : null,
        });

        store.UpdateLastCall(webhook.Id, timeProvider.GetLocalNow().DateTime, call.Status);
    }

    /// <summary>
    /// The API key header is redacted whatever its name (the configured redacted headers cover the defaults).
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

        public bool InFlight { get; set; }

        public int? AttemptNumber { get; set; }

        public WebhookCallStatus Status { get; set; } = WebhookCallStatus.Failed;

        public string? Error { get; set; }

        public IncomingWebhookResponse? Response { get; set; }

        /// <summary>
        /// Log a summary row only (rate-limited and duplicate calls).
        /// </summary>
        public bool Summary { get; set; }

        public IncomingWebhookResponse Reject(WebhookCallStatus status, IncomingWebhookResponse response, string? error)
        {
            Status = status;
            Response = response;
            Error = error;
            return response;
        }
    }
}
