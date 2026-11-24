using Kentico.Xperience.Labs.Webhooks.Admin.Incoming.Pipeline;
using Kentico.Xperience.Labs.Webhooks.Admin.Logging;
using Kentico.Xperience.Labs.Webhooks.Admin.Transport;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Operations;

/// <summary>
/// Replays dead-lettered queued incoming calls: the original message goes back to the inbox (with a fresh attempt
/// count) and the dead letter is deleted. Outgoing deliveries are replayed through <c>IWebhookDeliveryService</c> instead.
/// </summary>
internal sealed class WebhookDeadLetterService(IWebhookInbox inbox, IWebhooksEventLogger logger)
{
    private const int MAX_BATCHES = 20;
    private static readonly TimeSpan visibility = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Whether the inbox can list dead letters (built-in transports; not a custom one).
    /// </summary>
    public bool IsAvailable => inbox is IWebhookQueueInspector;

    /// <summary>
    /// Replays the dead letters that match: every one when both filters are empty, the calls of one webhook, or one
    /// call (webhook and message ID). Returns how many were queued again.
    /// </summary>
    public async Task<int> ReplayIncomingAsync(Guid? webhookGuid, string? messageId, CancellationToken cancellationToken)
    {
        if (inbox is not IWebhookQueueInspector inspector)
        {
            return 0;
        }

        int replayed = 0;
        for (int batch = 0; batch < MAX_BATCHES; batch++)
        {
            var messages = await inspector.ReceiveDeadLettersAsync(32, visibility, cancellationToken);
            if (messages.Count == 0)
            {
                break;
            }

            foreach (var message in messages)
            {
                var letter = WebhookDeadLetter.TryParse(message.Body);
                var queued = letter is null ? null : IncomingQueueMessage.TryParse(letter.Body);
                if (letter is null || queued is null || !Matches(queued, webhookGuid, messageId))
                {
                    // Not ours to replay: it becomes visible again after the short visibility timeout.
                    continue;
                }

                await inbox.EnqueueAsync([letter.Body], null, cancellationToken);
                await inspector.DeleteDeadLetterAsync(message, cancellationToken);
                replayed++;
            }

            if (messageId is not null && replayed > 0)
            {
                break;
            }
        }

        if (replayed > 0)
        {
            logger.LogInformation("DEAD_LETTERS_REPLAYED", $"{replayed} dead-lettered incoming calls were queued again{(webhookGuid is null ? string.Empty : $" (webhook {webhookGuid})")}{(messageId is null ? string.Empty : $", message {messageId}")}.");
        }

        return replayed;
    }

    internal static bool Matches(IncomingQueueMessage queued, Guid? webhookGuid, string? messageId) =>
        (webhookGuid is null || queued.WebhookGuid == webhookGuid)
        && (messageId is null || string.Equals(queued.MessageId, messageId, StringComparison.Ordinal));
}
