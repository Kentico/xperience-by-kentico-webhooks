using System.Data;
using System.Globalization;
using System.Text;

using Kentico.Xperience.Labs.Webhooks.Admin.Data;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Transport;

/// <summary>
/// <see cref="IWebhookQueue"/> over the <see cref="QueueMessageInfo"/> table. A receive hides rows by moving
/// <c>VisibleAfter</c> forward and stamping a new pop receipt in one <c>UPDATE ... OUTPUT</c> (READPAST, so instances
/// never receive the same row at the same time). Dead letters move to the <c>{queue}-dead-letter</c> queue name.
/// </summary>
internal class DatabaseWebhookQueue(string queueName, TimeProvider timeProvider) : IWebhookQueue, IWebhookQueueInspector
{
    private const int COLUMNS_PER_ROW = 4;
    private const int MAX_RECEIVE = 32;

    public string QueueName { get; } = queueName;

    public async Task EnqueueAsync(IReadOnlyCollection<string> messages, TimeSpan? visibilityDelay = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        if (messages.Count == 0)
        {
            return;
        }

        var now = Now();
        var visibleAfter = now + (visibilityDelay ?? TimeSpan.Zero);
        foreach (string[] chunk in messages.Chunk(WebhookSql.MAX_PARAMETERS / COLUMNS_PER_ROW))
        {
            var parameters = new SqlParameters()
                .Set("@QueueName", QueueName)
                .Set("@VisibleAfter", visibleAfter)
                .Set("@Now", now);
            var sql = new StringBuilder($"INSERT INTO [{WebhookSql.QUEUE_MESSAGE_TABLE}] ([QueueMessageQueueName], [QueueMessageBody], [QueueMessageVisibleAfter], [QueueMessageDequeueCount], [QueueMessageCreatedWhen]) VALUES ");
            for (int i = 0; i < chunk.Length; i++)
            {
                if (i > 0)
                {
                    sql.Append(", ");
                }
                sql.Append(CultureInfo.InvariantCulture, $"(@QueueName, @Body{i}, @VisibleAfter, 0, @Now)");
                parameters.Set($"@Body{i}", chunk[i]);
            }

            await WebhookSql.ExecuteAsync(sql.ToString(), parameters, cancellationToken);
        }
    }

    public Task<IReadOnlyList<WebhookQueueMessage>> ReceiveAsync(int maxMessages, TimeSpan visibilityTimeout, CancellationToken cancellationToken = default)
    {
        var now = Now();
        var parameters = new SqlParameters()
            .Set("@QueueName", QueueName)
            .Set("@Now", now)
            .Set("@Until", now + visibilityTimeout)
            .Set("@Max", Math.Clamp(maxMessages, 1, MAX_RECEIVE));

        const string sql = $"""
            WITH [Next] AS (
                SELECT TOP (@Max) * FROM [{WebhookSql.QUEUE_MESSAGE_TABLE}] WITH (ROWLOCK, READPAST, UPDLOCK)
                WHERE [QueueMessageQueueName] = @QueueName AND [QueueMessageVisibleAfter] <= @Now
                ORDER BY [QueueMessageVisibleAfter], [QueueMessageID]
            )
            UPDATE [Next] SET
                [QueueMessageVisibleAfter] = @Until,
                [QueueMessageDequeueCount] = [QueueMessageDequeueCount] + 1,
                [QueueMessagePopReceipt] = NEWID()
            OUTPUT inserted.[QueueMessageID], inserted.[QueueMessagePopReceipt], inserted.[QueueMessageBody], inserted.[QueueMessageDequeueCount], inserted.[QueueMessageCreatedWhen];
            """;

        var table = WebhookSql.Query(sql, parameters);
        var result = new List<WebhookQueueMessage>(table.Rows.Count);
        foreach (DataRow row in table.Rows)
        {
            result.Add(new WebhookQueueMessage(
                WebhookSql.GetInt(row, "QueueMessageID").ToString(CultureInfo.InvariantCulture),
                ((Guid)row["QueueMessagePopReceipt"]).ToString("N"),
                WebhookSql.GetString(row, "QueueMessageBody") ?? string.Empty,
                WebhookSql.GetInt(row, "QueueMessageDequeueCount"),
                new DateTimeOffset(WebhookSql.GetDateTime(row, "QueueMessageCreatedWhen") ?? now)));
        }

        return Task.FromResult<IReadOnlyList<WebhookQueueMessage>>(result);
    }

    public Task CompleteAsync(WebhookQueueMessage message, CancellationToken cancellationToken = default) =>
        WebhookSql.ExecuteAsync(
            $"DELETE FROM [{WebhookSql.QUEUE_MESSAGE_TABLE}] WHERE [QueueMessageID] = @ID AND [QueueMessagePopReceipt] = @Receipt",
            Key(message),
            cancellationToken);

    public Task AbandonAsync(WebhookQueueMessage message, TimeSpan delay, CancellationToken cancellationToken = default) =>
        WebhookSql.ExecuteAsync(
            $"UPDATE [{WebhookSql.QUEUE_MESSAGE_TABLE}] SET [QueueMessageVisibleAfter] = @VisibleAfter, [QueueMessagePopReceipt] = NULL WHERE [QueueMessageID] = @ID AND [QueueMessagePopReceipt] = @Receipt",
            Key(message).Set("@VisibleAfter", Now() + (delay < TimeSpan.Zero ? TimeSpan.Zero : delay)),
            cancellationToken);

    public Task DeadLetterAsync(WebhookQueueMessage message, string reason, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        var now = Now();
        string body = new WebhookDeadLetter(message.Body, reason, message.DequeueCount, timeProvider.GetUtcNow()).ToJson();

        return WebhookSql.ExecuteAsync(
            $"UPDATE [{WebhookSql.QUEUE_MESSAGE_TABLE}] SET [QueueMessageQueueName] = @DeadLetterQueue, [QueueMessageBody] = @Body, [QueueMessageVisibleAfter] = @Now, [QueueMessagePopReceipt] = NULL WHERE [QueueMessageID] = @ID AND [QueueMessagePopReceipt] = @Receipt",
            Key(message)
                .Set("@DeadLetterQueue", WebhookQueueNames.DeadLetter(QueueName))
                .Set("@Body", body)
                .Set("@Now", now),
            cancellationToken);
    }

    public Task<WebhookQueueCounts> GetCountsAsync(CancellationToken cancellationToken = default)
    {
        var table = WebhookSql.Query(
            $"SELECT SUM(CASE WHEN [QueueMessageQueueName] = @QueueName THEN 1 ELSE 0 END) AS [Messages], SUM(CASE WHEN [QueueMessageQueueName] = @DeadLetterQueue THEN 1 ELSE 0 END) AS [DeadLetters] FROM [{WebhookSql.QUEUE_MESSAGE_TABLE}] WHERE [QueueMessageQueueName] IN (@QueueName, @DeadLetterQueue)",
            new SqlParameters().Set("@QueueName", QueueName).Set("@DeadLetterQueue", WebhookQueueNames.DeadLetter(QueueName)));
        var row = table.Rows.Count > 0 ? table.Rows[0] : null;

        return Task.FromResult(row is null
            ? new WebhookQueueCounts(0, 0)
            : new WebhookQueueCounts(WebhookSql.GetLong(row, "Messages"), WebhookSql.GetLong(row, "DeadLetters")));
    }

    public Task<IReadOnlyList<WebhookQueueMessage>> ReceiveDeadLettersAsync(int maxMessages, TimeSpan visibilityTimeout, CancellationToken cancellationToken = default) =>
        DeadLetters.ReceiveAsync(maxMessages, visibilityTimeout, cancellationToken);

    public Task DeleteDeadLetterAsync(WebhookQueueMessage message, CancellationToken cancellationToken = default) =>
        DeadLetters.CompleteAsync(message, cancellationToken);

    // Dead-letter rows form a queue of their own (the queue name with the dead-letter suffix).
    private DatabaseWebhookQueue DeadLetters => field ??= new DatabaseWebhookQueue(WebhookQueueNames.DeadLetter(QueueName), timeProvider);

    private static SqlParameters Key(WebhookQueueMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        return new SqlParameters()
            .Set("@ID", int.Parse(message.MessageId, CultureInfo.InvariantCulture))
            .Set("@Receipt", Guid.ParseExact(message.Receipt, "N"));
    }

    private DateTime Now() => timeProvider.GetLocalNow().DateTime;
}

internal sealed class DatabaseWebhookOutbox(string queueName, TimeProvider timeProvider) : DatabaseWebhookQueue(queueName, timeProvider), IWebhookOutbox;

internal sealed class DatabaseWebhookInbox(string queueName, TimeProvider timeProvider) : DatabaseWebhookQueue(queueName, timeProvider), IWebhookInbox;
