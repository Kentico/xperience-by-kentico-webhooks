namespace Kentico.Xperience.Labs.Webhooks.Admin.Transport;

/// <summary>
/// Message counts of a queue and its dead-letter queue. Azure counts are approximate.
/// </summary>
/// <param name="Messages">Messages in the queue (visible or hidden).</param>
/// <param name="DeadLetters">Messages in the dead-letter queue.</param>
internal sealed record WebhookQueueCounts(long Messages, long DeadLetters);

/// <summary>
/// Operations on a built-in queue that the administration needs: counts for the dashboard, and reading and removing
/// dead letters (replay, purge). Implemented by the Azure Storage and database queues; a custom transport has none.
/// </summary>
internal interface IWebhookQueueInspector
{
    /// <summary>
    /// Queue name (without the dead-letter suffix).
    /// </summary>
    public string QueueName { get; }

    public Task<WebhookQueueCounts> GetCountsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Receives up to <paramref name="maxMessages"/> dead letters and hides them for <paramref name="visibilityTimeout"/>.
    /// Message bodies are <see cref="WebhookDeadLetter"/> JSON.
    /// </summary>
    public Task<IReadOnlyList<WebhookQueueMessage>> ReceiveDeadLettersAsync(int maxMessages, TimeSpan visibilityTimeout, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a received dead letter.
    /// </summary>
    public Task DeleteDeadLetterAsync(WebhookQueueMessage message, CancellationToken cancellationToken = default);
}
