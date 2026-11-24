using System.Text.Json;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Outgoing;

/// <summary>
/// Built-in transformer <see cref="CODE_NAME"/>: sends the Standard Webhooks payload
/// (<c>{"type":…,"timestamp":…,"data":…}</c>) as JSON to the webhook's target URL. Supports batching: several events
/// are sent as a JSON array of payloads, each with its message <c>id</c>, so receivers can drop duplicates per event.
/// </summary>
public sealed class PassthroughWebhookTransformer : IOutgoingWebhookTransformer
{
    /// <summary>
    /// Code name.
    /// </summary>
    public const string CODE_NAME = "kentico.passthrough";

    /// <summary>
    /// Display name.
    /// </summary>
    public const string DISPLAY_NAME = "Pass-through JSON";

    /// <inheritdoc />
    public bool SupportsBatching => true;

    /// <inheritdoc />
    public Task<OutgoingWebhookRequest> TransformAsync(OutgoingWebhookContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        return Task.FromResult(new OutgoingWebhookRequest(context.TargetUrl, context.Envelope.ToPayloadJson()));
    }

    /// <inheritdoc />
    public Task<OutgoingWebhookRequest> TransformBatchAsync(OutgoingWebhookBatchContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        return Task.FromResult(new OutgoingWebhookRequest(context.TargetUrl, ToBatchPayloadJson(context.Envelopes)));
    }

    /// <summary>
    /// JSON array of payloads: <c>[{"id":…,"type":…,"timestamp":…,"data":…}, …]</c>.
    /// </summary>
    public static byte[] ToBatchPayloadJson(IEnumerable<WebhookEnvelope> envelopes)
    {
        ArgumentNullException.ThrowIfNull(envelopes);

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartArray();
            foreach (var envelope in envelopes)
            {
                envelope.WritePayload(writer, includeId: true);
            }
            writer.WriteEndArray();
        }

        return stream.ToArray();
    }
}
