using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Outgoing;

/// <summary>
/// A Standard Webhooks message: the ID sent in the <c>webhook-id</c> header and the
/// <c>type</c> / <c>timestamp</c> / <c>data</c> payload, plus metadata about the event source.
/// </summary>
public sealed class WebhookEnvelope
{
    /// <summary>
    /// Prefix of generated message IDs.
    /// </summary>
    public const string MESSAGE_ID_PREFIX = "msg_";

    private static readonly JsonSerializerOptions storageOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>
    /// Message ID (<c>webhook-id</c> header). Stays the same on every retry and replay so receivers can drop duplicates.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// Event type, for example <c>content.published</c> or <c>custom.order-shipped</c>.
    /// </summary>
    public required string Type { get; init; }

    /// <summary>
    /// When the event happened.
    /// </summary>
    public required DateTimeOffset Timestamp { get; init; }

    /// <summary>
    /// Event data.
    /// </summary>
    public required JsonElement Data { get; init; }

    /// <summary>
    /// Where the event came from. Not part of the default payload.
    /// </summary>
    public WebhookEventSource? Source { get; init; }

    /// <summary>
    /// Per-webhook sequence number assigned when the delivery is stored. 0 until then.
    /// </summary>
    public long SequenceNumber { get; init; }

    /// <summary>
    /// Ordering key: deliveries with the same key are sent in sequence order.
    /// </summary>
    public string? OrderingKey { get; init; }

    /// <summary>
    /// Sent from the test console: the payload gets <c>"test": true</c> (next to <c>type</c>, <c>timestamp</c>, and
    /// <c>data</c>) so receivers can ignore it. Real events never have the field.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsTest { get; init; }

    /// <summary>
    /// Creates a new message ID: <c>msg_</c> + a time-ordered GUID (version 7) in hex.
    /// </summary>
    public static string NewMessageId() => MESSAGE_ID_PREFIX + Guid.CreateVersion7().ToString("N");

    /// <summary>
    /// The Standard Webhooks payload: <c>{"type":…,"timestamp":…,"data":…}</c>, UTF-8 JSON.
    /// </summary>
    public byte[] ToPayloadJson()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            WritePayload(writer);
        }

        return stream.ToArray();
    }

    /// <summary>
    /// Writes the Standard Webhooks payload object.
    /// </summary>
    public void WritePayload(Utf8JsonWriter writer) => WritePayload(writer, includeId: false);

    /// <summary>
    /// Writes the Standard Webhooks payload object, optionally with the message ID first (<c>"id"</c>, used in batches).
    /// </summary>
    public void WritePayload(Utf8JsonWriter writer, bool includeId)
    {
        ArgumentNullException.ThrowIfNull(writer);

        writer.WriteStartObject();
        if (includeId)
        {
            writer.WriteString("id", Id);
        }
        writer.WriteString("type", Type);
        writer.WriteString("timestamp", Timestamp.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture));
        if (IsTest)
        {
            writer.WriteBoolean("test", true);
        }
        writer.WritePropertyName("data");
        Data.WriteTo(writer);
        writer.WriteEndObject();
    }

    /// <summary>
    /// Serializes the whole envelope, metadata included, for storage on a delivery.
    /// </summary>
    public string ToStorageJson() => JsonSerializer.Serialize(this, storageOptions);

    /// <summary>
    /// Reads an envelope written by <see cref="ToStorageJson"/>.
    /// </summary>
    public static WebhookEnvelope FromStorageJson(string json) =>
        JsonSerializer.Deserialize<WebhookEnvelope>(json, storageOptions)
            ?? throw new JsonException("The envelope JSON is empty.");
}

/// <summary>
/// The object or item an event was raised for.
/// </summary>
/// <param name="ObjectType">Object type or content type name, for example <c>om.contact</c>.</param>
/// <param name="ObjectId">Object or item ID.</param>
/// <param name="ObjectGuid">Object or item GUID.</param>
/// <param name="Name">Code name or display name, if known.</param>
public sealed record WebhookEventSource(string ObjectType, int? ObjectId = null, Guid? ObjectGuid = null, string? Name = null);
