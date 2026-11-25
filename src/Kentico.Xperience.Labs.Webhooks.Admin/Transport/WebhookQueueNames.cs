using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Transport;

/// <summary>
/// Queue and blob container names derived from <see cref="KenticoLabsWebhooksOptions.QueueNamePrefix"/>.
/// </summary>
/// <param name="Prefix">The configured prefix, for example <c>kentico-labs-webhooks</c>.</param>
public sealed record WebhookQueueNames(string Prefix)
{
    /// <summary>
    /// Suffix of dead-letter queues.
    /// </summary>
    public const string DEAD_LETTER_SUFFIX = "-dead-letter";

    /// <summary>
    /// Queue of outgoing delivery IDs.
    /// </summary>
    public string Outgoing => $"{Prefix}-outgoing";

    /// <summary>
    /// Queue of incoming calls processed in queued mode.
    /// </summary>
    public string Incoming => $"{Prefix}-incoming";

    /// <summary>
    /// Blob container for large incoming bodies.
    /// </summary>
    public string IncomingBlobContainer => $"{Prefix}-incoming";

    /// <summary>
    /// Dead-letter queue of <paramref name="queueName"/>.
    /// </summary>
    public static string DeadLetter(string queueName) => queueName + DEAD_LETTER_SUFFIX;
}

/// <summary>
/// Body of a message in a dead-letter queue: the original message body plus why it was moved.
/// </summary>
/// <param name="Body">Original message body.</param>
/// <param name="Reason">Why the message was dead-lettered.</param>
/// <param name="DequeueCount">How many times the message was received.</param>
/// <param name="DeadLetteredWhen">When it was moved (UTC).</param>
public sealed record WebhookDeadLetter(string Body, string Reason, int DequeueCount, DateTimeOffset DeadLetteredWhen)
{
    private static readonly JsonSerializerOptions options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>
    /// JSON written to the dead-letter queue.
    /// </summary>
    public string ToJson() => JsonSerializer.Serialize(this, options);

    /// <summary>
    /// Reads a dead-letter message body; <see langword="null"/> when it is not one.
    /// </summary>
    public static WebhookDeadLetter? TryParse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<WebhookDeadLetter>(json, options);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
