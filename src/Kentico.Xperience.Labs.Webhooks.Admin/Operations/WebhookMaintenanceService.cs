using System.Data;
using System.Globalization;

using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Incoming.Pipeline;
using Kentico.Xperience.Labs.Webhooks.Admin.Logging;
using Kentico.Xperience.Labs.Webhooks.Admin.Transport;

using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Operations;

/// <summary>
/// What one maintenance run did.
/// </summary>
internal sealed record WebhookMaintenanceResult(
    int Requeued,
    int CallLogPurged,
    int ChangeHistoryPurged,
    int DeliveriesPurged,
    int BlockedBacklogPurged,
    int QueueMessagesPurged,
    int DeadLettersPurged,
    int BlobsPurged,
    IReadOnlyList<string> Errors)
{
    /// <summary>
    /// One line for the scheduled task's last result.
    /// </summary>
    public string Summary =>
        string.Create(CultureInfo.InvariantCulture,
            $"Requeued {Requeued}; purged call log {CallLogPurged}, change history {ChangeHistoryPurged}, deliveries {DeliveriesPurged}, blocked webhooks' pending deliveries {BlockedBacklogPurged}, queue rows {QueueMessagesPurged}, dead letters {DeadLettersPurged}, blobs {BlobsPurged}.")
        + (Errors.Count == 0 ? string.Empty : " Errors: " + string.Join(" ", Errors));
}

/// <summary>
/// SQL of the maintenance run (pure, unit tested).
/// </summary>
internal static class WebhookMaintenanceSql
{
    private const string D = WebhookSql.DELIVERY_TABLE;
    private const string W = WebhookSql.OUTGOING_WEBHOOK_TABLE;
    private const string Q = WebhookSql.QUEUE_MESSAGE_TABLE;

    /// <summary>
    /// Stalled deliveries to queue again: the head of each active webhook (per ordering key for per-source-object
    /// webhooks) when it is Sending with an expired claim, or Pending and due for longer than the stall time
    /// (its queue message was lost or never written). Only heads: the deliveries behind them follow after each success.
    /// </summary>
    public const string STALLED_DELIVERIES = $"""
        WITH [Heads] AS (
            SELECT d.[DeliveryID], d.[DeliveryStatus], d.[DeliveryClaimedUntil], d.[DeliveryNextAttemptWhen], d.[DeliveryCreatedWhen],
                ROW_NUMBER() OVER (
                    PARTITION BY d.[DeliveryOutgoingWebhookID],
                        CASE WHEN w.[OutgoingWebhookOrderingMode] = 'PerSourceObject' THEN ISNULL(d.[DeliveryOrderingKey], CAST(d.[DeliveryID] AS nvarchar(20))) ELSE N'' END
                    ORDER BY d.[DeliverySequenceNumber]) AS [Position]
            FROM [{D}] d
            INNER JOIN [{W}] w ON w.[OutgoingWebhookID] = d.[DeliveryOutgoingWebhookID]
            WHERE d.[DeliveryStatus] IN ('Pending', 'Sending')
                AND w.[OutgoingWebhookStatus] = 'Active'
                AND w.[OutgoingWebhookEnabled] = 1
                AND w.[OutgoingWebhookEnabledEnvironment] = @Environment
        )
        SELECT TOP (@Max) [DeliveryID] FROM [Heads]
        WHERE [Position] = 1 AND (
            ([DeliveryStatus] = 'Sending' AND [DeliveryClaimedUntil] < @Now)
            OR ([DeliveryStatus] = 'Pending' AND ISNULL([DeliveryNextAttemptWhen], [DeliveryCreatedWhen]) < @StalledBefore))
        ORDER BY [DeliveryID]
        """;

    /// <summary>
    /// Deletes up to @Batch call log rows older than @Cutoff.
    /// </summary>
    public const string PURGE_CALL_LOG = "DELETE TOP (@Batch) FROM [KenticoLabsWebhooks_CallLog] WHERE [CallLogCreatedWhen] < @Cutoff";

    /// <summary>
    /// Deletes up to @Batch change history rows older than @Cutoff.
    /// </summary>
    public const string PURGE_CHANGE_HISTORY = "DELETE TOP (@Batch) FROM [KenticoLabsWebhooks_ChangeHistory] WHERE [ChangeHistoryCreatedWhen] < @Cutoff";

    /// <summary>
    /// Deletes up to @Batch finished deliveries completed before @Cutoff. A Failed delivery that still blocks its webhook stays.
    /// </summary>
    public const string PURGE_DELIVERIES = $"""
        DELETE TOP (@Batch) d FROM [{D}] d
        WHERE ISNULL(d.[DeliveryCompletedWhen], d.[DeliveryCreatedWhen]) < @Cutoff
            AND (d.[DeliveryStatus] IN ('Succeeded', 'Skipped', 'Dropped')
                OR (d.[DeliveryStatus] = 'Failed' AND NOT EXISTS (SELECT 1 FROM [{W}] w WHERE w.[OutgoingWebhookBlockedDeliveryID] = d.[DeliveryID])))
        """;

    /// <summary>
    /// Deletes up to @Batch Pending deliveries of Blocked webhooks created before @Cutoff (call log retention), so a
    /// webhook left Blocked does not keep event data forever. The delivery that blocked the webhook stays.
    /// </summary>
    public const string PURGE_BLOCKED_BACKLOG = $"""
        DELETE TOP (@Batch) d FROM [{D}] d
        INNER JOIN [{W}] w ON w.[OutgoingWebhookID] = d.[DeliveryOutgoingWebhookID]
        WHERE w.[OutgoingWebhookStatus] = 'Blocked'
            AND d.[DeliveryStatus] = 'Pending'
            AND d.[DeliveryCreatedWhen] < @Cutoff
            AND d.[DeliveryID] <> ISNULL(w.[OutgoingWebhookBlockedDeliveryID], 0)
        """;

    /// <summary>
    /// Deletes up to @Batch database-transport outbox rows that are not being handled (visible) and whose delivery is
    /// finished or gone: leftovers of duplicate messages (requeue, replay).
    /// </summary>
    public const string PURGE_FINISHED_QUEUE_MESSAGES = $"""
        DELETE TOP (@Batch) q FROM [{Q}] q
        WHERE q.[QueueMessageQueueName] = @OutgoingQueue
            AND q.[QueueMessageVisibleAfter] <= @Now
            AND NOT EXISTS (
                SELECT 1 FROM [{D}] d
                WHERE d.[DeliveryID] = TRY_CAST(q.[QueueMessageBody] AS int) AND d.[DeliveryStatus] IN ('Pending', 'Sending'))
        """;
}

/// <summary>
/// The work of the maintenance scheduled task: requeues stalled deliveries, purges the call log, change history,
/// finished deliveries and queue rows, old or stale dead letters, and old incoming body blobs.
/// </summary>
internal sealed class WebhookMaintenanceService(
    IWebhookOutbox outbox,
    IWebhookInbox inbox,
    IIncomingPayloadStore payloads,
    WebhookTransportProvider transport,
    IOptionsMonitor<KenticoLabsWebhooksOptions> options,
    TimeProvider timeProvider,
    IWebhooksEventLogger logger)
{
    /// <summary>
    /// A due Pending delivery untouched this long is requeued.
    /// </summary>
    internal static readonly TimeSpan StalledAfter = TimeSpan.FromMinutes(5);

    internal const int MAX_REQUEUE = 1000;
    internal const int DELETE_BATCH = 5000;

    // Dead letters and blobs looked at per run (each Azure receive returns at most 32).
    private const int MAX_DEAD_LETTER_BATCHES = 20;
    private const int MAX_BLOBS = 2000;
    private static readonly TimeSpan deadLetterVisibility = TimeSpan.FromSeconds(30);

    public async Task<WebhookMaintenanceResult> RunAsync(CancellationToken cancellationToken)
    {
        var settings = options.CurrentValue;
        var now = timeProvider.GetLocalNow().DateTime;
        var callLogCutoff = now.AddDays(-settings.CallLogRetentionDays);
        var historyCutoff = now.AddDays(-settings.ChangeHistoryRetentionDays);
        var errors = new List<string>();

        int requeued = await Step(errors, "requeue", () => RequeueStalledAsync(now, settings.EnvironmentName ?? string.Empty, cancellationToken));
        int callLog = await Step(errors, "call log", () => Task.FromResult(DeleteInBatches(WebhookMaintenanceSql.PURGE_CALL_LOG, callLogCutoff)));
        int history = await Step(errors, "change history", () => Task.FromResult(DeleteInBatches(WebhookMaintenanceSql.PURGE_CHANGE_HISTORY, historyCutoff)));
        int deliveries = await Step(errors, "deliveries", () => Task.FromResult(DeleteInBatches(WebhookMaintenanceSql.PURGE_DELIVERIES, callLogCutoff)));
        int blockedBacklog = await Step(errors, "blocked backlog", () => Task.FromResult(PurgeBlockedBacklog(callLogCutoff, settings.CallLogRetentionDays)));
        int queueRows = await Step(errors, "queue rows", () => Task.FromResult(DeleteInBatches(
            WebhookMaintenanceSql.PURGE_FINISHED_QUEUE_MESSAGES,
            callLogCutoff,
            p => p.Set("@OutgoingQueue", transport.Names.Outgoing).Set("@Now", now))));
        int deadLetters = await Step(errors, "outgoing dead letters", () => PruneOutgoingDeadLettersAsync(callLogCutoff, cancellationToken));
        deadLetters += await Step(errors, "incoming dead letters", () => PruneIncomingDeadLettersAsync(callLogCutoff, cancellationToken));
        int blobs = await Step(errors, "blobs", () => PurgeBlobsAsync(callLogCutoff, cancellationToken));

        var result = new WebhookMaintenanceResult(requeued, callLog, history, deliveries, blockedBacklog, queueRows, deadLetters, blobs, errors);
        if (errors.Count > 0)
        {
            logger.LogWarning("MAINTENANCE_FAILED", result.Summary);
        }

        return result;
    }

    private async Task<int> RequeueStalledAsync(DateTime now, string environment, CancellationToken cancellationToken)
    {
        var table = WebhookSql.Query(
            WebhookMaintenanceSql.STALLED_DELIVERIES,
            new SqlParameters()
                .Set("@Max", MAX_REQUEUE)
                .Set("@Now", now)
                .Set("@StalledBefore", now - StalledAfter)
                .Set("@Environment", environment));
        var ids = table.Rows.Cast<DataRow>().Select(r => WebhookSql.GetInt(r, "DeliveryID").ToString(CultureInfo.InvariantCulture)).ToList();
        if (ids.Count > 0)
        {
            await outbox.EnqueueAsync(ids, null, cancellationToken);
            logger.LogInformation("DELIVERIES_REQUEUED", $"{ids.Count} stalled deliveries were queued again: {string.Join(", ", ids.Take(20))}{(ids.Count > 20 ? ", …" : string.Empty)}.");
        }

        return ids.Count;
    }

    // Events that never reached the target are lost here, so the run says so in the event log.
    private int PurgeBlockedBacklog(DateTime cutoff, int retentionDays)
    {
        int purged = DeleteInBatches(WebhookMaintenanceSql.PURGE_BLOCKED_BACKLOG, cutoff);
        if (purged > 0)
        {
            logger.LogWarning(
                "BLOCKED_BACKLOG_PURGED",
                string.Create(CultureInfo.InvariantCulture, $"{purged} pending deliveries of Blocked outgoing webhooks were older than {retentionDays} days ({nameof(KenticoLabsWebhooksOptions.CallLogRetentionDays)}) and were deleted without being sent."));
        }

        return purged;
    }

    private static int DeleteInBatches(string sql, DateTime cutoff, Action<SqlParameters>? extra = null)
    {
        int total = 0;
        int deleted;
        do
        {
            var parameters = new SqlParameters().Set("@Batch", DELETE_BATCH).Set("@Cutoff", cutoff);
            extra?.Invoke(parameters);
            deleted = WebhookSql.Execute(sql, parameters);
            total += deleted;
        }
        while (deleted >= DELETE_BATCH);

        return total;
    }

    // Outgoing dead letters exist for deliveries that blocked their webhook. Once the delivery was replayed or skipped
    // (no longer Failed), or it is older than the retention, the dead letter is noise.
    private Task<int> PruneOutgoingDeadLettersAsync(DateTime cutoff, CancellationToken cancellationToken) =>
        PruneDeadLettersAsync(outbox as IWebhookQueueInspector, (letter, _) =>
        {
            if (letter.DeadLetteredWhen.LocalDateTime < cutoff)
            {
                return Task.FromResult(true);
            }

            if (!int.TryParse(letter.Body, NumberStyles.None, CultureInfo.InvariantCulture, out int deliveryId))
            {
                return Task.FromResult(false);
            }

            var table = WebhookSql.Query(
                $"SELECT [DeliveryStatus] FROM [{WebhookSql.DELIVERY_TABLE}] WHERE [DeliveryID] = @ID",
                new SqlParameters().Set("@ID", deliveryId));

            return Task.FromResult(table.Rows.Count == 0 || WebhookSql.GetString(table.Rows[0], "DeliveryStatus") != nameof(WebhookDeliveryStatus.Failed));
        }, cancellationToken);

    // Incoming dead letters hold the call (and its blob) for a replay until the retention ends.
    private Task<int> PruneIncomingDeadLettersAsync(DateTime cutoff, CancellationToken cancellationToken) =>
        PruneDeadLettersAsync(inbox as IWebhookQueueInspector, async (letter, ct) =>
        {
            if (letter.DeadLetteredWhen.LocalDateTime >= cutoff)
            {
                return false;
            }

            if (IncomingQueueMessage.TryParse(letter.Body) is { } queued)
            {
                await payloads.DeleteBodyAsync(queued, ct);
            }

            return true;
        }, cancellationToken);

    private static async Task<int> PruneDeadLettersAsync(IWebhookQueueInspector? inspector, Func<WebhookDeadLetter, CancellationToken, Task<bool>> shouldDelete, CancellationToken cancellationToken)
    {
        if (inspector is null)
        {
            return 0;
        }

        int deleted = 0;
        for (int batch = 0; batch < MAX_DEAD_LETTER_BATCHES; batch++)
        {
            var messages = await inspector.ReceiveDeadLettersAsync(32, deadLetterVisibility, cancellationToken);
            if (messages.Count == 0)
            {
                break;
            }

            foreach (var message in messages)
            {
                var letter = WebhookDeadLetter.TryParse(message.Body);
                if (letter is null || await shouldDelete(letter, cancellationToken))
                {
                    await inspector.DeleteDeadLetterAsync(message, cancellationToken);
                    deleted++;
                }
            }
        }

        return deleted;
    }

    // Bodies of queued incoming calls that are still in blob storage after the retention: dead letters already purged,
    // or blobs left behind by a crash.
    private async Task<int> PurgeBlobsAsync(DateTime cutoff, CancellationToken cancellationToken)
    {
        if (transport.GetIncomingBlobContainer() is not { } container)
        {
            return 0;
        }

        var cutoffUtc = new DateTimeOffset(cutoff).ToUniversalTime();
        int seen = 0;
        int deleted = 0;
        await foreach (var blob in container.GetBlobsAsync(cancellationToken: cancellationToken))
        {
            if (++seen > MAX_BLOBS)
            {
                break;
            }

            if (blob.Properties.LastModified is { } modified && modified < cutoffUtc)
            {
                await container.DeleteBlobIfExistsAsync(blob.Name, cancellationToken: cancellationToken);
                deleted++;
            }
        }

        return deleted;
    }

    private async Task<int> Step(List<string> errors, string name, Func<Task<int>> step)
    {
        try
        {
            return await step();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogException("MAINTENANCE_STEP_FAILED", ex, $"Webhook maintenance step '{name}' failed.");
            errors.Add($"{name}: {ex.Message}");
            return 0;
        }
    }
}
