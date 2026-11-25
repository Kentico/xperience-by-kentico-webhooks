using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

using Kentico.Xperience.Labs.Webhooks.Admin.Components;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Logging;
using Kentico.Xperience.Labs.Webhooks.Admin.Security;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Outgoing.Delivery;

/// <summary>
/// Result of one HTTP attempt.
/// </summary>
internal sealed record WebhookSendResult
{
    public required bool Success { get; init; }

    public required string MessageId { get; init; }

    public int? StatusCode { get; init; }

    public string? Error { get; init; }

    public TimeSpan Duration { get; init; }

    public string? Method { get; init; }

    public string? Url { get; init; }

    public IReadOnlyList<KeyValuePair<string, string>> RequestHeaders { get; init; } = [];

    public ReadOnlyMemory<byte> RequestBody { get; init; }

    public string? RequestContentType { get; init; }

    public IReadOnlyList<KeyValuePair<string, string>> ResponseHeaders { get; init; } = [];

    public ReadOnlyMemory<byte> ResponseBody { get; init; }

    public string? ResponseContentType { get; init; }
}

/// <summary>
/// Transforms, signs, and sends one request for one or more envelopes of a webhook.
/// </summary>
internal interface IWebhookRequestSender
{
    public Task<WebhookSendResult> SendAsync(OutgoingWebhookInfo webhook, IReadOnlyList<WebhookEnvelope> envelopes, int attemptNumber, CancellationToken cancellationToken);
}

internal sealed class WebhookRequestSender(
    IWebhookComponentRegistry registry,
    IServiceScopeFactory scopeFactory,
    IWebhookTargetUrlValidator urlValidator,
    IWebhookSecretProtector secretProtector,
    IHttpClientFactory httpClientFactory,
    IOptionsMonitor<KenticoLabsWebhooksOptions> options,
    TimeProvider timeProvider) : IWebhookRequestSender
{
    public const string HTTP_CLIENT_NAME = "KenticoLabsWebhooks.Outgoing";

    // Bytes of the response body kept for the call log.
    private const int MAX_RESPONSE_BYTES = 64 * 1024;

    public async Task<WebhookSendResult> SendAsync(OutgoingWebhookInfo webhook, IReadOnlyList<WebhookEnvelope> envelopes, int attemptNumber, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(webhook);
        ArgumentNullException.ThrowIfNull(envelopes);

        string messageId = BatchMessageId(envelopes);
        var settings = options.CurrentValue;

        OutgoingWebhookRequest request;
        try
        {
            request = await TransformAsync(webhook, envelopes, attemptNumber, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return Failure(messageId, $"Transformer '{webhook.OutgoingWebhookTransformerCodeName}' failed: {ex.Message}");
        }

        var validation = await urlValidator.ValidateAsync(request.Url.AbsoluteUri, cancellationToken);
        if (!validation.IsValid)
        {
            return Failure(messageId, $"Target URL rejected: {validation.Error}", request);
        }

        var secrets = new List<string>(2);
        var now = timeProvider.GetUtcNow();
        if (!TryGetSecrets(webhook, now.LocalDateTime, secrets, out string? secretError))
        {
            return Failure(messageId, secretError, request);
        }
        if (!TryGetCredential(webhook, out string? credential, out string? credentialError))
        {
            return Failure(messageId, credentialError, request);
        }

        using var message = BuildMessage(webhook, request, messageId, now, secrets, credential);
        message.Options.Set(WebhookHttpHandler.AddressesKey, validation.Addresses);
        var requestHeaders = RedactCredentials(Headers(message.Headers, message.Content?.Headers), HeaderName(webhook));

        var timeout = webhook.OutgoingWebhookTimeoutSeconds > 0 ? TimeSpan.FromSeconds(webhook.OutgoingWebhookTimeoutSeconds) : settings.Sender.DefaultTimeout;
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);

        var stopwatch = Stopwatch.StartNew();
        try
        {
            var client = httpClientFactory.CreateClient(HTTP_CLIENT_NAME);
            using var response = await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeoutSource.Token);
            byte[] body = await ReadLimitedAsync(response.Content, timeoutSource.Token);
            stopwatch.Stop();

            int status = (int)response.StatusCode;
            bool success = status is >= 200 and < 300;

            return new WebhookSendResult
            {
                Success = success,
                MessageId = messageId,
                StatusCode = status,
                Error = success ? null : $"HTTP {status} {response.ReasonPhrase}".TrimEnd(),
                Duration = stopwatch.Elapsed,
                Method = request.Method.Method,
                Url = request.Url.AbsoluteUri,
                RequestHeaders = requestHeaders,
                RequestBody = request.Body,
                RequestContentType = request.ContentType,
                ResponseHeaders = Headers(response.Headers, response.Content.Headers),
                ResponseBody = body,
                ResponseContentType = response.Content.Headers.ContentType?.ToString(),
            };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Failure(messageId, $"Timed out after {timeout.TotalSeconds:0.#} s.", request, requestHeaders, stopwatch.Elapsed);
        }
        catch (HttpRequestException ex)
        {
            return Failure(messageId, $"Request failed: {ex.Message}", request, requestHeaders, stopwatch.Elapsed);
        }
        catch (SocketException ex)
        {
            return Failure(messageId, $"Connection failed: {ex.Message}", request, requestHeaders, stopwatch.Elapsed);
        }
    }

    /// <summary>
    /// <c>webhook-id</c> of a request: the message ID of a single envelope; for a batch, <c>msg_</c> + lowercase hex of the
    /// first 16 bytes of SHA-256 over every member message ID in batch order (36 characters, like a single ID). A retry of
    /// the same batch keeps its ID; a batch with other members gets another.
    /// </summary>
    internal static string BatchMessageId(IReadOnlyList<WebhookEnvelope> envelopes)
    {
        if (envelopes.Count == 1)
        {
            return envelopes[0].Id;
        }

        // Header values cannot contain a line feed, so the joined IDs are unambiguous.
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', envelopes.Select(e => e.Id))));

        return WebhookEnvelope.MESSAGE_ID_PREFIX + Convert.ToHexStringLower(hash, 0, 16);
    }

    private async Task<OutgoingWebhookRequest> TransformAsync(OutgoingWebhookInfo webhook, IReadOnlyList<WebhookEnvelope> envelopes, int attemptNumber, CancellationToken cancellationToken)
    {
        var reference = new WebhookReference(webhook.OutgoingWebhookID, webhook.OutgoingWebhookGUID, webhook.OutgoingWebhookCodeName, webhook.OutgoingWebhookName);
        var targetUrl = new Uri(webhook.OutgoingWebhookTargetUrl.Trim(), UriKind.Absolute);
        string? settingsJson = string.IsNullOrWhiteSpace(webhook.OutgoingWebhookSettingsJson) ? null : webhook.OutgoingWebhookSettingsJson;

        await using var scope = scopeFactory.CreateAsyncScope();
        var transformer = registry.CreateOutgoingTransformer(webhook.OutgoingWebhookTransformerCodeName, scope.ServiceProvider);

        return envelopes.Count == 1
            ? await transformer.TransformAsync(new OutgoingWebhookContext(reference, targetUrl, envelopes[0], settingsJson, attemptNumber), cancellationToken)
            : await transformer.TransformBatchAsync(new OutgoingWebhookBatchContext(reference, targetUrl, envelopes, settingsJson, attemptNumber), cancellationToken);
    }

    /// <summary>
    /// Current signing secret, plus the previous one while its rotation window is open.
    /// </summary>
    private bool TryGetSecrets(OutgoingWebhookInfo webhook, DateTime now, List<string> secrets, out string? error)
    {
        error = null;
        foreach (var (stored, valid, current) in new[]
        {
            (webhook.OutgoingWebhookSigningSecret, true, true),
            (webhook.OutgoingWebhookSigningSecretPrevious, webhook.OutgoingWebhookSigningSecretPreviousExpiresWhen > now, false),
        })
        {
            if (string.IsNullOrWhiteSpace(stored) || !valid)
            {
                continue;
            }
            if (!secretProtector.TryUnprotect(stored, WebhookSecretContext.For(webhook, current ? nameof(OutgoingWebhookInfo.OutgoingWebhookSigningSecret) : nameof(OutgoingWebhookInfo.OutgoingWebhookSigningSecretPrevious)), out string? secret))
            {
                // A previous secret from another environment's key is skipped; only the current one must work.
                if (!current)
                {
                    continue;
                }

                error = "The signing secret cannot be decrypted in this environment (different encryption key). Generate a new signing secret.";
                return false;
            }

            secrets.Add(secret);
        }

        return true;
    }

    private bool TryGetCredential(OutgoingWebhookInfo webhook, out string? credential, out string? error)
    {
        credential = null;
        error = null;
        if (!Enum.TryParse<WebhookTargetAuthType>(webhook.OutgoingWebhookTargetAuthType, true, out var authType) || authType == WebhookTargetAuthType.None)
        {
            return true;
        }
        if (string.IsNullOrWhiteSpace(webhook.OutgoingWebhookTargetCredential))
        {
            error = $"Target authentication is {authType}, but no credential is set.";
            return false;
        }
        if (!secretProtector.TryUnprotect(webhook.OutgoingWebhookTargetCredential, WebhookSecretContext.For(webhook, nameof(OutgoingWebhookInfo.OutgoingWebhookTargetCredential)), out credential))
        {
            error = "The target credential cannot be decrypted in this environment (different encryption key). Set it again.";
            return false;
        }

        return true;
    }

    internal static HttpRequestMessage BuildMessage(OutgoingWebhookInfo webhook, OutgoingWebhookRequest request, string messageId, DateTimeOffset timestamp, IReadOnlyList<string> secrets, string? credential)
    {
        var message = new HttpRequestMessage(request.Method, request.Url);
        var content = new ByteArrayContent(request.Body.ToArray());
        content.Headers.ContentType = MediaTypeHeaderValue.Parse(request.ContentType);
        message.Content = content;

        foreach (var (name, value) in request.Headers)
        {
            if (IsReserved(name, webhook))
            {
                continue;
            }
            if (!message.Headers.TryAddWithoutValidation(name, value))
            {
                content.Headers.TryAddWithoutValidation(name, value);
            }
        }

        if (credential is not null && Enum.TryParse<WebhookTargetAuthType>(webhook.OutgoingWebhookTargetAuthType, true, out var authType))
        {
            switch (authType)
            {
                case WebhookTargetAuthType.Bearer:
                    message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential);
                    break;
                case WebhookTargetAuthType.Basic:
                    message.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(credential)));
                    break;
                case WebhookTargetAuthType.Header:
                    message.Headers.TryAddWithoutValidation(HeaderName(webhook), credential);
                    break;
                case WebhookTargetAuthType.None:
                default:
                    break;
            }
        }

        message.Headers.TryAddWithoutValidation(StandardWebhooks.HEADER_ID, messageId);
        message.Headers.TryAddWithoutValidation(StandardWebhooks.HEADER_TIMESTAMP, StandardWebhooks.FormatTimestamp(timestamp));
        if (secrets.Count > 0)
        {
            message.Headers.TryAddWithoutValidation(StandardWebhooks.HEADER_SIGNATURE, StandardWebhooks.Sign(messageId, timestamp, request.Body.Span, secrets));
        }

        return message;
    }

    // Headers the sender owns: transformer values with these names are ignored.
    private static bool IsReserved(string name, OutgoingWebhookInfo webhook) =>
        name.Equals(StandardWebhooks.HEADER_ID, StringComparison.OrdinalIgnoreCase)
        || name.Equals(StandardWebhooks.HEADER_TIMESTAMP, StringComparison.OrdinalIgnoreCase)
        || name.Equals(StandardWebhooks.HEADER_SIGNATURE, StringComparison.OrdinalIgnoreCase)
        || name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)
        || name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)
        || (!string.Equals(webhook.OutgoingWebhookTargetAuthType, nameof(WebhookTargetAuthType.None), StringComparison.OrdinalIgnoreCase)
            && (name.Equals("Authorization", StringComparison.OrdinalIgnoreCase) || name.Equals(HeaderName(webhook), StringComparison.OrdinalIgnoreCase)));

    private static string HeaderName(OutgoingWebhookInfo webhook) =>
        string.IsNullOrWhiteSpace(webhook.OutgoingWebhookTargetAuthHeaderName) ? "X-Api-Key" : webhook.OutgoingWebhookTargetAuthHeaderName.Trim();

    private static List<KeyValuePair<string, string>> Headers(HttpHeaders headers, HttpHeaders? contentHeaders) =>
        [.. headers.Concat(contentHeaders ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>())
            .Select(h => new KeyValuePair<string, string>(h.Key, string.Join(", ", h.Value)))];

    /// <summary>
    /// Recorded request headers (call log, test console): the webhook's credential header and the always-redacted headers
    /// (<c>Authorization</c>, …) keep their name with the value <c>[redacted]</c>, whatever the auth type.
    /// </summary>
    internal static List<KeyValuePair<string, string>> RedactCredentials(IEnumerable<KeyValuePair<string, string>> headers, string credentialHeaderName) =>
        [.. headers.Select(h => WebhookCallLogRedactor.IsAlwaysRedacted(h.Key) || string.Equals(h.Key, credentialHeaderName, StringComparison.OrdinalIgnoreCase)
            ? new KeyValuePair<string, string>(h.Key, WebhookCallLogRedactor.REDACTED)
            : h)];

    private static async Task<byte[]> ReadLimitedAsync(HttpContent content, CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        byte[] chunk = new byte[8192];
        int read;
        while (buffer.Length < MAX_RESPONSE_BYTES && (read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
        {
            await buffer.WriteAsync(chunk.AsMemory(0, (int)Math.Min(read, MAX_RESPONSE_BYTES - buffer.Length)), cancellationToken);
        }

        return buffer.ToArray();
    }

    private static WebhookSendResult Failure(string messageId, string? error, OutgoingWebhookRequest? request = null, IReadOnlyList<KeyValuePair<string, string>>? requestHeaders = null, TimeSpan duration = default) =>
        new()
        {
            Success = false,
            MessageId = messageId,
            Error = error,
            Duration = duration,
            Method = request?.Method.Method,
            Url = request?.Url.AbsoluteUri,
            RequestHeaders = requestHeaders ?? [],
            RequestBody = request?.Body ?? default,
            RequestContentType = request?.ContentType,
        };
}

/// <summary>
/// Primary handler of the outgoing HTTP client: no redirects (a redirect could lead to a private address), no proxy, and
/// connections only to the addresses the URL validator resolved and checked, so a second DNS lookup cannot point elsewhere
/// (DNS rebinding).
/// </summary>
internal static class WebhookHttpHandler
{
    public static readonly HttpRequestOptionsKey<IReadOnlyList<IPAddress>> AddressesKey = new("KenticoLabsWebhooks.Addresses");

    public static SocketsHttpHandler Create() =>
        new()
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            // A proxy connects to the host by name, bypassing the checked addresses of ConnectCallback.
            UseProxy = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            ConnectCallback = ConnectAsync,
        };

    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            if (context.InitialRequestMessage.Options.TryGetValue(AddressesKey, out var addresses) && addresses.Count > 0)
            {
                await socket.ConnectAsync([.. addresses], context.DnsEndPoint.Port, cancellationToken);
            }
            else
            {
                await socket.ConnectAsync(context.DnsEndPoint, cancellationToken);
            }

            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
