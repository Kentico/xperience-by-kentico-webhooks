using Azure.Storage;
using Azure.Storage.Blobs;
using Azure.Storage.Queues;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Transport;

/// <summary>
/// <see cref="IWebhookQueue"/> over an Azure Storage queue. The queue and its <c>-dead-letter</c> queue are created on
/// first use (<c>CreateIfNotExists</c>). Messages never expire; a received message is hidden for the visibility timeout,
/// deleted on completion, and made visible again after a delay on abandon.
/// </summary>
internal class AzureStorageWebhookQueue : IWebhookQueue, IWebhookQueueInspector
{
    // Azure Storage Queues return at most 32 messages per receive.
    private const int MAX_RECEIVE = 32;

    // -1 seconds: the message never expires (default is 7 days).
    private static readonly TimeSpan neverExpires = TimeSpan.FromSeconds(-1);

    private readonly QueueClient queue;
    private readonly QueueClient deadLetterQueue;
    private readonly TimeProvider timeProvider;
    private readonly Lock createLock = new();
    private Task? createTask;

    public AzureStorageWebhookQueue(AzureStorageQueueClientFactory clients, string queueName, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(clients);

        QueueName = queueName;
        queue = clients.GetQueue(queueName);
        deadLetterQueue = clients.GetQueue(WebhookQueueNames.DeadLetter(queueName));
        this.timeProvider = timeProvider;
    }

    public string QueueName { get; }

    /// <summary>
    /// Creates the queue and its dead-letter queue when missing. Runs once; after a failure (for example storage not
    /// reachable yet at startup) the next call tries again.
    /// </summary>
    public Task EnsureCreatedAsync()
    {
        lock (createLock)
        {
            if (createTask is null || createTask.IsFaulted || createTask.IsCanceled)
            {
                createTask = CreateQueuesAsync(CancellationToken.None);
            }

            return createTask;
        }
    }

    public async Task EnqueueAsync(IReadOnlyCollection<string> messages, TimeSpan? visibilityDelay = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        await EnsureCreatedAsync();

        foreach (string message in messages)
        {
            await queue.SendMessageAsync(message, visibilityDelay is { } d && d > TimeSpan.Zero ? d : null, neverExpires, cancellationToken);
        }
    }

    public async Task<IReadOnlyList<WebhookQueueMessage>> ReceiveAsync(int maxMessages, TimeSpan visibilityTimeout, CancellationToken cancellationToken = default)
    {
        await EnsureCreatedAsync();

        var response = await queue.ReceiveMessagesAsync(Math.Clamp(maxMessages, 1, MAX_RECEIVE), visibilityTimeout, cancellationToken);

        return [.. response.Value.Select(m => new WebhookQueueMessage(
            m.MessageId,
            m.PopReceipt,
            m.Body.ToString(),
            (int)m.DequeueCount,
            m.InsertedOn ?? timeProvider.GetUtcNow()))];
    }

    public async Task CompleteAsync(WebhookQueueMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        await queue.DeleteMessageAsync(message.MessageId, message.Receipt, cancellationToken);
    }

    public async Task AbandonAsync(WebhookQueueMessage message, TimeSpan delay, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        await queue.UpdateMessageAsync(message.MessageId, message.Receipt, visibilityTimeout: delay < TimeSpan.Zero ? TimeSpan.Zero : delay, cancellationToken: cancellationToken);
    }

    public async Task DeadLetterAsync(WebhookQueueMessage message, string reason, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        await EnsureCreatedAsync();

        string body = new WebhookDeadLetter(message.Body, reason, message.DequeueCount, timeProvider.GetUtcNow()).ToJson();
        await deadLetterQueue.SendMessageAsync(body, null, neverExpires, cancellationToken);
        await queue.DeleteMessageAsync(message.MessageId, message.Receipt, cancellationToken);
    }

    public async Task<WebhookQueueCounts> GetCountsAsync(CancellationToken cancellationToken = default)
    {
        await EnsureCreatedAsync();

        var messages = await queue.GetPropertiesAsync(cancellationToken);
        var deadLetters = await deadLetterQueue.GetPropertiesAsync(cancellationToken);

        return new WebhookQueueCounts(messages.Value.ApproximateMessagesCount, deadLetters.Value.ApproximateMessagesCount);
    }

    public async Task<IReadOnlyList<WebhookQueueMessage>> ReceiveDeadLettersAsync(int maxMessages, TimeSpan visibilityTimeout, CancellationToken cancellationToken = default)
    {
        await EnsureCreatedAsync();

        var response = await deadLetterQueue.ReceiveMessagesAsync(Math.Clamp(maxMessages, 1, MAX_RECEIVE), visibilityTimeout, cancellationToken);

        return [.. response.Value.Select(m => new WebhookQueueMessage(
            m.MessageId,
            m.PopReceipt,
            m.Body.ToString(),
            (int)m.DequeueCount,
            m.InsertedOn ?? timeProvider.GetUtcNow()))];
    }

    public async Task DeleteDeadLetterAsync(WebhookQueueMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        await deadLetterQueue.DeleteMessageAsync(message.MessageId, message.Receipt, cancellationToken);
    }

    private async Task CreateQueuesAsync(CancellationToken cancellationToken)
    {
        await queue.CreateIfNotExistsAsync(cancellationToken: cancellationToken);
        await deadLetterQueue.CreateIfNotExistsAsync(cancellationToken: cancellationToken);
    }
}

internal sealed class AzureStorageWebhookOutbox(AzureStorageQueueClientFactory clients, string queueName, TimeProvider timeProvider)
    : AzureStorageWebhookQueue(clients, queueName, timeProvider), IWebhookOutbox;

internal sealed class AzureStorageWebhookInbox(AzureStorageQueueClientFactory clients, string queueName, TimeProvider timeProvider)
    : AzureStorageWebhookQueue(clients, queueName, timeProvider), IWebhookInbox;

/// <summary>
/// Creates queue and blob clients for the configured storage account (shared key).
/// </summary>
internal sealed class AzureStorageQueueClientFactory(AzureStorageAccountSettings account)
{
    private readonly StorageSharedKeyCredential credential = new(account.AccountName, account.SharedKey);

    public AzureStorageAccountSettings Account { get; } = account;

    public QueueClient GetQueue(string queueName) =>
        new(new Uri($"{Account.QueueEndpoint}/{queueName}"), credential);

    public BlobContainerClient GetBlobContainer(string containerName) =>
        new(new Uri($"{Account.BlobEndpoint}/{containerName}"), credential);
}
