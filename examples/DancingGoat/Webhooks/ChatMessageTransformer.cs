#nullable enable

using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Labs.Webhooks.Admin.Outgoing;

namespace DancingGoat.Webhooks;

/// <summary>
/// Sample outgoing transformer: turns events into a chat message (<c>{"channel": "...", "text": "..."}</c>), the body
/// shape of Slack-style incoming webhooks. Batches become one message with a line per event.
/// </summary>
public sealed class ChatMessageTransformer : IOutgoingWebhookTransformer<ChatMessageTransformerSettings>
{
    public const string CODE_NAME = "dancinggoat.chat-message";

    public const string DISPLAY_NAME = "Chat message (sample)";

    public bool SupportsBatching => true;

    public Task<OutgoingWebhookRequest> TransformAsync(OutgoingWebhookContext<ChatMessageTransformerSettings> context, CancellationToken cancellationToken) =>
        Task.FromResult(OutgoingWebhookRequest.Json(context, new ChatMessage(context.Settings.Channel, Describe(context.Envelope))));

    public Task<OutgoingWebhookRequest> TransformBatchAsync(OutgoingWebhookBatchContext<ChatMessageTransformerSettings> context, CancellationToken cancellationToken) =>
        Task.FromResult(OutgoingWebhookRequest.Json(context, new ChatMessage(context.Settings.Channel, string.Join("\n", context.Envelopes.Select(Describe)))));

    // For example: "Page 'Coffee beverages explained' was published in channel DancingGoatPages (en)."
    internal static string Describe(WebhookEnvelope envelope)
    {
        string name = Read(envelope.Data, "displayName") ?? Read(envelope.Data, "name") ?? envelope.Source?.Name ?? "(unnamed)";
        string? channel = Read(envelope.Data, "channel");
        string? language = Read(envelope.Data, "language");

        string where = (channel, language) switch
        {
            ({ } c, { } l) => $" in channel {c} ({l})",
            ({ } c, null) => $" in channel {c}",
            (null, { } l) => $" ({l})",
            _ => string.Empty,
        };

        return envelope.Type switch
        {
            WebhookEventTypes.PAGE_PUBLISHED => $"Page '{name}' was published{where}.",
            WebhookEventTypes.PAGE_UNPUBLISHED => $"Page '{name}' was unpublished{where}.",
            WebhookEventTypes.PAGE_DELETED => $"Page '{name}' was deleted{where}.",
            WebhookEventTypes.CONTENT_PUBLISHED => $"Content item '{name}' was published{where}.",
            WebhookEventTypes.FORM_SUBMITTED => $"Form '{Read(envelope.Data, "formDisplayName") ?? Read(envelope.Data, "form")}' was submitted{where}.",
            _ => $"{envelope.Type}: {name}{where}.",
        };
    }

    private static string? Read(JsonElement data, string property) =>
        data.ValueKind == JsonValueKind.Object && data.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private sealed record ChatMessage(string Channel, string Text);
}

/// <summary>
/// Settings of <see cref="ChatMessageTransformer"/>, shown on the webhook's Settings tab.
/// </summary>
public sealed class ChatMessageTransformerSettings
{
    [TextInputComponent(Label = "Chat channel", ExplanationText = "Channel the message is posted to, for example #content.", Order = 10)]
    public string Channel { get; set; } = "#general";
}
