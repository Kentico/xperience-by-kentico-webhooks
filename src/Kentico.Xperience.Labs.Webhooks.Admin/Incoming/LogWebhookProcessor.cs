using System.Text;

using Kentico.Xperience.Labs.Webhooks.Admin.Logging;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Incoming;

/// <summary>
/// Built-in processor <see cref="CODE_NAME"/>: writes a summary of each call (message ID, content type, size,
/// start of the body) to the event log and returns 200. Useful for testing a sender.
/// </summary>
internal sealed class LogWebhookProcessor(IWebhooksEventLogger logger) : IIncomingWebhookProcessor
{
    /// <summary>
    /// Code name.
    /// </summary>
    public const string CODE_NAME = "kentico.log";

    /// <summary>
    /// Display name.
    /// </summary>
    public const string DISPLAY_NAME = "Write to event log";

    internal const int MAX_SUMMARY_CHARS = 500;

    public Task<IncomingWebhookResult> ProcessAsync(IncomingWebhookContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        logger.LogInformation("INCOMING_WEBHOOK_LOGGED", BuildSummary(context));

        return Task.FromResult(IncomingWebhookResult.Success());
    }

    internal static string BuildSummary(IncomingWebhookContext context)
    {
        string body = context.BodyAsString();
        bool truncated = body.Length > MAX_SUMMARY_CHARS;

        return new StringBuilder()
            .AppendLine($"Webhook: {context.Webhook.Name} ({context.Webhook.CodeName})")
            .AppendLine($"Message ID: {context.MessageId}")
            .AppendLine($"Timestamp: {context.Timestamp:O}")
            .AppendLine($"Content type: {context.ContentType ?? "(none)"}")
            .AppendLine($"Body: {context.Body.Length} bytes{(truncated ? $", first {MAX_SUMMARY_CHARS} characters" : string.Empty)}")
            .Append(truncated ? body[..MAX_SUMMARY_CHARS] : body)
            .ToString();
    }
}
