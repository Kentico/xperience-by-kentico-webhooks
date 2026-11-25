using System.Text.Json;

namespace WebhookReceiver;

/// <summary>Behavior of a named receiving endpoint (<c>PUT /endpoints/{name}</c>).</summary>
public sealed class EndpointConfig
{
    public string? Name { get; set; }

    /// <summary><c>whsec_...</c> secret used to verify signatures. None: requests are recorded unchecked.</summary>
    public string? Secret { get; set; }

    /// <summary>The next n requests get <see cref="FailStatus"/>; counts down per request.</summary>
    public int FailNext { get; set; }

    public int FailStatus { get; set; } = 500;

    /// <summary>Wait before responding (for sender timeout tests).</summary>
    public int DelayMs { get; set; }

    public int ResponseStatus { get; set; } = 200;

    public string? ResponseBody { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>What the receiver answered to a recorded request.</summary>
public sealed record RecordedResponse(int Status, string Body, int DelayMs);

/// <summary>One request received on <c>/hooks/{name}</c>.</summary>
public sealed record RecordedRequest(
    string Id,
    string Endpoint,
    DateTimeOffset ReceivedAt,
    string Method,
    string Path,
    string Query,
    Dictionary<string, string> Headers,
    string BodyBase64,
    string? BodyText,
    int BodyLength,
    string? WebhookId,
    bool Duplicate,
    SignatureCheck Signature,
    RecordedResponse Response);

/// <summary>An outgoing call made by <c>/send</c> (the simulator acting as an external sender).</summary>
public class SendRequest
{
    /// <summary>Target URL, for example an Xperience incoming webhook endpoint.</summary>
    public string? Url { get; set; }

    public string Method { get; set; } = "POST";

    /// <summary>Signs with Standard Webhooks headers when set.</summary>
    public string? Secret { get; set; }

    public string? ApiKey { get; set; }

    public string ApiKeyHeader { get; set; } = "X-Api-Key";

    /// <summary>JSON body; <see cref="RawBody"/> wins when both are set.</summary>
    public JsonElement? Payload { get; set; }

    public string? RawBody { get; set; }

    public string ContentType { get; set; } = "application/json";

    /// <summary>Default: a new <c>msg_...</c> id per message.</summary>
    public string? MessageId { get; set; }

    /// <summary>Unix seconds. Default: now.</summary>
    public long? Timestamp { get; set; }

    /// <summary>Sent as <c>webhook-signature</c> instead of the computed one (negative tests).</summary>
    public string? Signature { get; set; }

    public Dictionary<string, string>? Headers { get; set; }
}

/// <summary><c>POST /send/batch</c>: the same message <see cref="Count"/> times.</summary>
public sealed class BatchSendRequest : SendRequest
{
    public int Count { get; set; } = 1;

    public int Parallelism { get; set; } = 1;
}

public sealed record SentMessage(
    string Url,
    string Method,
    Dictionary<string, string> Headers,
    string? BodyText);

/// <summary>Result of one <c>/send</c> call; also what <c>/sent</c> lists. <c>Status</c> is 0 when no response arrived.</summary>
public sealed record SendResult(
    string Id,
    DateTimeOffset SentAt,
    string MessageId,
    SentMessage Request,
    int Status,
    Dictionary<string, string> Headers,
    string Body,
    long DurationMs,
    string? Error);

public sealed record BatchSendResult(int Count, Dictionary<string, int> StatusCounts, int Errors, long DurationMs);
