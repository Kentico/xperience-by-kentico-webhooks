using System.Net;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Incoming.Pipeline;

/// <summary>
/// An HTTP call to the incoming endpoint, independent of ASP.NET Core (the endpoint adapts <c>HttpContext</c>).
/// </summary>
internal sealed class IncomingWebhookRequest
{
    public required Guid WebhookGuid { get; init; }

    public string Method { get; init; } = "POST";

    /// <summary>
    /// Request URL without the query string.
    /// </summary>
    public required string Url { get; init; }

    /// <summary>
    /// Headers, case insensitive; repeated headers joined with a comma.
    /// </summary>
    public required IReadOnlyDictionary<string, string> Headers { get; init; }

    public long? ContentLength { get; init; }

    public string? ContentType { get; init; }

    /// <summary>
    /// Client address (after forwarded headers middleware, when the application configures it).
    /// </summary>
    public IPAddress? RemoteIpAddress { get; init; }

    /// <summary>
    /// Reads the body; returns <see langword="null"/> when it is longer than the given number of bytes. Throws
    /// <see cref="OperationCanceledException"/> when the token is cancelled (read deadline, aborted request) and
    /// <see cref="IOException"/> when the body cannot be read.
    /// </summary>
    public required Func<int, CancellationToken, Task<byte[]?>> ReadBodyAsync { get; init; }
}

/// <summary>
/// The response to an incoming call.
/// </summary>
internal sealed record IncomingWebhookResponse(int StatusCode, string? Body = null, string? ContentType = null)
{
    /// <summary>
    /// Sent as <c>Retry-After</c> (whole seconds, rounded up).
    /// </summary>
    public TimeSpan? RetryAfter { get; init; }
}

/// <summary>
/// How a processor run ended.
/// </summary>
internal enum IncomingProcessingOutcomeKind
{
    Success,
    Rejected,
    RetryLater,
    Failed,
    TimedOut,
}

/// <summary>
/// Outcome of one processor run.
/// </summary>
/// <param name="Kind">How it ended.</param>
/// <param name="Result">The processor's result (Success, Rejected, RetryLater).</param>
/// <param name="Error">Error for the call log (RetryLater reason, exception message, timeout).</param>
internal sealed record IncomingProcessingOutcome(IncomingProcessingOutcomeKind Kind, IncomingWebhookResult? Result, string? Error)
{
    /// <summary>
    /// The processor ignored the timeout and is still running: completes when it ends (its DI scope is disposed then).
    /// Callers keep their concurrency slot until then.
    /// </summary>
    public Task? StillRunning { get; init; }

    public static IncomingProcessingOutcome FromResult(IncomingWebhookResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        return result.Kind switch
        {
            IncomingWebhookResultKind.Success => new(IncomingProcessingOutcomeKind.Success, result, null),
            IncomingWebhookResultKind.Rejected => new(IncomingProcessingOutcomeKind.Rejected, result, result.Reason),
            IncomingWebhookResultKind.RetryLater or _ => new(IncomingProcessingOutcomeKind.RetryLater, result, result.Reason),
        };
    }

    public static IncomingProcessingOutcome Failure(string error) => new(IncomingProcessingOutcomeKind.Failed, null, error);

    public static IncomingProcessingOutcome Timeout(TimeSpan timeout) =>
        new(IncomingProcessingOutcomeKind.TimedOut, null, $"The processor did not finish within {timeout.TotalSeconds:0.#} seconds.");
}
