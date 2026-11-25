using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace WebhookReceiver;

/// <summary>
/// Acts as an external system calling Xperience: builds the message, signs it with Standard Webhooks
/// headers when a secret is given, sends it, and records the exchange.
/// </summary>
public sealed class Sender(IHttpClientFactory httpClientFactory, FileStore store)
{
    public const string HttpClientName = "sender";

    public async Task<SendResult> Send(SendRequest request, CancellationToken cancellationToken)
    {
        var sentAt = DateTimeOffset.UtcNow;
        string messageId = request.MessageId ?? $"msg_{Guid.NewGuid():N}";
        long timestamp = request.Timestamp ?? sentAt.ToUnixTimeSeconds();
        string? bodyText = request.RawBody ?? request.Payload?.GetRawText();
        byte[] body = bodyText is null ? [] : Encoding.UTF8.GetBytes(bodyText);

        using var message = new HttpRequestMessage(new HttpMethod(request.Method), request.Url);
        if (bodyText is not null)
        {
            message.Content = new ByteArrayContent(body);
            message.Content.Headers.TryAddWithoutValidation("Content-Type", request.ContentType);
        }

        AddSignature(message, request, messageId, timestamp, body);

        if (!string.IsNullOrEmpty(request.ApiKey))
        {
            message.Headers.TryAddWithoutValidation(request.ApiKeyHeader, request.ApiKey);
        }

        foreach (var (name, value) in request.Headers ?? [])
        {
            // Content headers (Content-Type, ...) are rejected by the request header collection
            if (!message.Headers.TryAddWithoutValidation(name, value) && message.Content is not null)
            {
                message.Content.Headers.Remove(name);
                message.Content.Headers.TryAddWithoutValidation(name, value);
            }
        }

        var sentRequest = new SentMessage(request.Url ?? "", request.Method, HeaderMap.From(message), bodyText);

        int status = 0;
        Dictionary<string, string> responseHeaders = [];
        string responseBody = "";
        string? error = null;
        var stopwatch = Stopwatch.StartNew();
        try
        {
            using var response = await httpClientFactory.CreateClient(HttpClientName).SendAsync(message, cancellationToken);
            status = (int)response.StatusCode;
            responseHeaders = HeaderMap.From(response);
            responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            error = ex.Message;
        }

        stopwatch.Stop();

        var result = new SendResult(store.NewId(sentAt), sentAt, messageId, sentRequest, status, responseHeaders, responseBody, stopwatch.ElapsedMilliseconds, error);
        store.RecordSent(result);

        return result;
    }

    /// <summary>Sends the same message <c>Count</c> times, <c>Parallelism</c> at a time (rate limit tests).</summary>
    public async Task<BatchSendResult> SendBatch(BatchSendRequest request, CancellationToken cancellationToken)
    {
        var statusCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        int errors = 0;
        var stopwatch = Stopwatch.StartNew();

        await Parallel.ForEachAsync(
            Enumerable.Range(0, request.Count),
            new ParallelOptions { MaxDegreeOfParallelism = request.Parallelism, CancellationToken = cancellationToken },
            async (_, token) =>
            {
                var result = await Send(request, token);
                lock (statusCounts)
                {
                    string key = result.Status.ToString(CultureInfo.InvariantCulture);
                    statusCounts[key] = statusCounts.GetValueOrDefault(key) + 1;
                    if (result.Error is not null)
                    {
                        errors++;
                    }
                }
            });

        return new(request.Count, statusCounts, errors, stopwatch.ElapsedMilliseconds);
    }

    // Standard Webhooks headers when a secret or a signature override is given
    private static void AddSignature(HttpRequestMessage message, SendRequest request, string messageId, long timestamp, byte[] body)
    {
        if (string.IsNullOrEmpty(request.Secret) && request.Signature is null)
        {
            return;
        }

        message.Headers.TryAddWithoutValidation(StandardWebhooks.IdHeader, messageId);
        message.Headers.TryAddWithoutValidation(StandardWebhooks.TimestampHeader, timestamp.ToString(CultureInfo.InvariantCulture));

        string? signature = request.Signature;
        if (signature is null && StandardWebhooks.TryDecodeSecret(request.Secret, out byte[] key))
        {
            signature = StandardWebhooks.Sign(key, messageId, timestamp, body);
        }

        if (signature is not null)
        {
            message.Headers.TryAddWithoutValidation(StandardWebhooks.SignatureHeader, signature);
        }
    }
}

public static class HeaderMap
{
    /// <summary>Header name (lowercase) to value; repeated headers joined with ", ".</summary>
    public static Dictionary<string, string> From(IHeaderDictionary headers) =>
        headers.ToDictionary(h => h.Key.ToLowerInvariant(), h => h.Value.ToString(), StringComparer.Ordinal);

    public static Dictionary<string, string> From(HttpRequestMessage message) =>
        Combine(message.Content is null ? message.Headers : message.Headers.Concat(message.Content.Headers));

    public static Dictionary<string, string> From(HttpResponseMessage response) =>
        Combine(response.Headers.Concat(response.Content.Headers));

    private static Dictionary<string, string> Combine(IEnumerable<KeyValuePair<string, IEnumerable<string>>> headers) =>
        headers
            .GroupBy(h => h.Key.ToLowerInvariant(), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => string.Join(", ", g.SelectMany(h => h.Value)), StringComparer.Ordinal);
}

public static class Utf8
{
    private static readonly UTF8Encoding strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>The body as text, or null when it is not valid UTF-8.</summary>
    public static string? TryDecode(byte[] bytes)
    {
        try
        {
            return strict.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }
}
