namespace Kentico.Xperience.Labs.Webhooks.Admin.Incoming;

/// <summary>
/// Outcome kind of an <see cref="IncomingWebhookResult"/>.
/// </summary>
public enum IncomingWebhookResultKind
{
    /// <summary>
    /// The call was processed.
    /// </summary>
    Success = 0,

    /// <summary>
    /// The payload is not acceptable; the call is not retried.
    /// </summary>
    Rejected = 1,

    /// <summary>
    /// Processing failed for a temporary reason; the call should be retried.
    /// </summary>
    RetryLater = 2,
}

/// <summary>
/// Result returned by an <see cref="IIncomingWebhookProcessor"/>. Create it with <see cref="Success"/>,
/// <see cref="Rejected"/>, or <see cref="RetryLater"/>.
/// </summary>
public sealed class IncomingWebhookResult
{
    private IncomingWebhookResult(IncomingWebhookResultKind kind, int statusCode, string? body, string? contentType, string? reason, TimeSpan? retryDelay)
    {
        Kind = kind;
        StatusCode = statusCode;
        Body = body;
        ContentType = contentType;
        Reason = reason;
        RetryDelay = retryDelay;
    }

    /// <summary>
    /// Outcome kind.
    /// </summary>
    public IncomingWebhookResultKind Kind { get; }

    /// <summary>
    /// HTTP status code returned to the sender in inline mode.
    /// </summary>
    public int StatusCode { get; }

    /// <summary>
    /// Response body returned to the sender in inline mode.
    /// </summary>
    public string? Body { get; }

    /// <summary>
    /// Content type of <see cref="Body"/>.
    /// </summary>
    public string? ContentType { get; }

    /// <summary>
    /// Why the call was rejected or should be retried. Written to the call log.
    /// </summary>
    public string? Reason { get; }

    /// <summary>
    /// Requested delay before a retry, if any.
    /// </summary>
    public TimeSpan? RetryDelay { get; }

    /// <summary>
    /// The call was processed.
    /// </summary>
    /// <param name="statusCode">2xx status code. Default 200.</param>
    /// <param name="body">Optional response body.</param>
    /// <param name="contentType">Content type of <paramref name="body"/>. Default <c>application/json</c>.</param>
    public static IncomingWebhookResult Success(int statusCode = 200, string? body = null, string? contentType = "application/json")
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(statusCode, 200);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(statusCode, 299);

        return new(IncomingWebhookResultKind.Success, statusCode, body, body is null ? null : contentType, null, null);
    }

    /// <summary>
    /// The payload is not acceptable; the call is not retried.
    /// </summary>
    /// <param name="statusCode">4xx status code, for example 400 or 422.</param>
    /// <param name="reason">Why the call was rejected. Returned to the sender and written to the call log.</param>
    public static IncomingWebhookResult Rejected(int statusCode, string reason)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(statusCode, 400);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(statusCode, 499);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        return new(IncomingWebhookResultKind.Rejected, statusCode, null, null, reason, null);
    }

    /// <summary>
    /// Processing failed for a temporary reason. Inline mode returns 503 so the sender retries; queued mode
    /// puts the call back on the queue.
    /// </summary>
    /// <param name="reason">Why processing failed. Written to the call log.</param>
    /// <param name="delay">Requested delay before the retry.</param>
    public static IncomingWebhookResult RetryLater(string reason, TimeSpan? delay = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (delay < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(delay), delay, "The delay must not be negative.");
        }

        return new(IncomingWebhookResultKind.RetryLater, 503, null, null, reason, delay);
    }
}
