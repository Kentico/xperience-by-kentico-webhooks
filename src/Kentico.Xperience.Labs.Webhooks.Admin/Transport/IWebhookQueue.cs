namespace Kentico.Xperience.Labs.Webhooks.Admin.Transport;

/// <summary>
/// A durable at-least-once queue. A received message stays hidden for a visibility timeout and comes back
/// unless it is completed, abandoned, or dead-lettered. Implemented over Azure Storage Queues or a database table.
/// </summary>
public interface IWebhookQueue
{
    /// <summary>
    /// Adds messages to the queue.
    /// </summary>
    /// <param name="messages">Message bodies (small text, for example delivery IDs). At most 48 KB each.</param>
    /// <param name="visibilityDelay">Delay before the messages can be received. <see langword="null"/> for none.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public Task EnqueueAsync(IReadOnlyCollection<string> messages, TimeSpan? visibilityDelay = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Receives up to <paramref name="maxMessages"/> visible messages and hides them for <paramref name="visibilityTimeout"/>.
    /// </summary>
    public Task<IReadOnlyList<WebhookQueueMessage>> ReceiveAsync(int maxMessages, TimeSpan visibilityTimeout, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a received message after it was handled.
    /// </summary>
    public Task CompleteAsync(WebhookQueueMessage message, CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns a received message to the queue; it becomes visible again after <paramref name="delay"/>.
    /// </summary>
    public Task AbandonAsync(WebhookQueueMessage message, TimeSpan delay, CancellationToken cancellationToken = default);

    /// <summary>
    /// Moves a received message to the dead-letter queue.
    /// </summary>
    public Task DeadLetterAsync(WebhookQueueMessage message, string reason, CancellationToken cancellationToken = default);
}

/// <summary>
/// Queue of outgoing deliveries (message body: delivery ID).
/// </summary>
public interface IWebhookOutbox : IWebhookQueue
{
}

/// <summary>
/// Queue of incoming calls processed in queued mode.
/// </summary>
public interface IWebhookInbox : IWebhookQueue
{
}

/// <summary>
/// A message received from an <see cref="IWebhookQueue"/>.
/// </summary>
/// <param name="MessageId">Transport message ID.</param>
/// <param name="Receipt">Token that proves the current receive (Azure pop receipt, database lease ID). Changes on each receive.</param>
/// <param name="Body">Message body.</param>
/// <param name="DequeueCount">How many times the message was received, including this time.</param>
/// <param name="InsertedOn">When the message was enqueued.</param>
public sealed record WebhookQueueMessage(string MessageId, string Receipt, string Body, int DequeueCount, DateTimeOffset InsertedOn);
