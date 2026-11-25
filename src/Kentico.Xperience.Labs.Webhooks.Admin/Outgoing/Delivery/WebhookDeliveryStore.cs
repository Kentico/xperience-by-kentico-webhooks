using System.Data;
using System.Globalization;
using System.Text;

using Kentico.Xperience.Labs.Webhooks.Admin.Data;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Outgoing.Delivery;

/// <summary>
/// A delivery row joined with its webhook's runtime state.
/// </summary>
internal sealed record DeliveryState(
    int DeliveryId,
    int WebhookId,
    string MessageId,
    string EnvelopeJson,
    long SequenceNumber,
    string? OrderingKey,
    WebhookDeliveryStatus Status,
    int AttemptCount,
    DateTime? NextAttemptWhen,
    DateTime? ClaimedUntil,
    bool WebhookExists,
    bool WebhookEnabled,
    string? WebhookEnabledEnvironment,
    OutgoingWebhookState WebhookStatus,
    int WebhookBlockedDeliveryId,
    WebhookOrderingMode OrderingMode);

/// <summary>
/// A delivery claimed for sending.
/// </summary>
internal sealed record ClaimedDelivery(int DeliveryId, string MessageId, string EnvelopeJson, long SequenceNumber, string? OrderingKey, int AttemptCount);

/// <summary>
/// A new delivery row.
/// </summary>
internal sealed record NewDelivery(int WebhookId, string MessageId, string EventType, string EnvelopeJson, long SequenceNumber, string? OrderingKey);

/// <summary>
/// SQL for deliveries and the webhook runtime state (direct SQL: high volume, and runtime columns must not go through
/// <c>IInfoProvider.Set</c>, which writes CI/CD files and change history).
/// </summary>
// Instance methods (not static) so the store is one injectable, replaceable service; most methods only run SQL.
#pragma warning disable S2325
internal sealed class WebhookDeliveryStore(TimeProvider timeProvider)
{
    private const string D = WebhookSql.DELIVERY_TABLE;
    private const string W = WebhookSql.OUTGOING_WEBHOOK_TABLE;
    private const int INSERT_COLUMNS = 7;

    // Statuses that hold back newer deliveries of the same webhook (or ordering key).
    internal const string UNFINISHED_STATUSES = "'Pending', 'Sending', 'Failed'";

    public DateTime Now() => timeProvider.GetLocalNow().DateTime;

    /// <summary>
    /// Reserves <paramref name="count"/> sequence numbers; returns the first, or <see langword="null"/> when the webhook no longer exists.
    /// </summary>
    public long? AllocateSequenceNumbers(int webhookId, int count)
    {
        var table = WebhookSql.Query(
            $"UPDATE [{W}] SET [OutgoingWebhookNextSequenceNumber] = ISNULL([OutgoingWebhookNextSequenceNumber], 1) + @Count OUTPUT ISNULL(deleted.[OutgoingWebhookNextSequenceNumber], 1) AS [First] WHERE [OutgoingWebhookID] = @ID",
            new SqlParameters().Set("@ID", webhookId).Set("@Count", count));

        return table.Rows.Count == 0 ? null : WebhookSql.GetLong(table.Rows[0], "First");
    }

    /// <summary>
    /// Unfinished deliveries of a webhook, counted up to @Max (reads at most @Max index rows).
    /// </summary>
    internal const string COUNT_UNFINISHED_SQL = $"SELECT COUNT(*) AS [Count] FROM (SELECT TOP (@Max) 1 AS [One] FROM [{D}] WHERE [DeliveryOutgoingWebhookID] = @ID AND [DeliveryStatus] IN ({UNFINISHED_STATUSES})) t";

    /// <summary>
    /// Number of unfinished (Pending, Sending, Failed) deliveries of a webhook, at most <paramref name="max"/>.
    /// </summary>
    public int CountUnfinished(int webhookId, int max)
    {
        var table = WebhookSql.Query(COUNT_UNFINISHED_SQL, new SqlParameters().Set("@ID", webhookId).Set("@Max", max));

        return table.Rows.Count == 0 ? 0 : WebhookSql.GetInt(table.Rows[0], "Count");
    }

    /// <summary>
    /// Inserts deliveries (status Pending); returns their IDs in input order.
    /// </summary>
    public IReadOnlyList<int> Insert(IReadOnlyList<NewDelivery> deliveries)
    {
        var ids = new List<int>(deliveries.Count);
        var now = Now();
        foreach (var chunk in deliveries.Chunk(WebhookSql.MAX_PARAMETERS / (INSERT_COLUMNS + 1)))
        {
            var parameters = new SqlParameters().Set("@Now", now);
            var sql = new StringBuilder($"""
                DECLARE @Inserted TABLE ([DeliveryID] int, [DeliveryGUID] uniqueidentifier);
                INSERT INTO [{D}] ([DeliveryGUID], [DeliveryOutgoingWebhookID], [DeliveryMessageID], [DeliveryEventType], [DeliveryEnvelopeJson], [DeliverySequenceNumber], [DeliveryOrderingKey], [DeliveryStatus], [DeliveryAttemptCount], [DeliveryCreatedWhen])
                OUTPUT inserted.[DeliveryID], inserted.[DeliveryGUID] INTO @Inserted
                VALUES
                """);
            var guids = new Guid[chunk.Length];
            for (int i = 0; i < chunk.Length; i++)
            {
                var d = chunk[i];
                guids[i] = Guid.NewGuid();
                sql.Append(i == 0 ? "\n" : ",\n");
                sql.Append(CultureInfo.InvariantCulture, $"(@G{i}, @W{i}, @M{i}, @E{i}, @J{i}, @S{i}, @K{i}, 'Pending', 0, @Now)");
                parameters
                    .Set($"@G{i}", guids[i])
                    .Set($"@W{i}", d.WebhookId)
                    .Set($"@M{i}", d.MessageId)
                    .Set($"@E{i}", d.EventType)
                    .Set($"@J{i}", d.EnvelopeJson)
                    .Set($"@S{i}", d.SequenceNumber)
                    .Set($"@K{i}", d.OrderingKey);
            }
            sql.Append(";\nSELECT [DeliveryID], [DeliveryGUID] FROM @Inserted;");

            var table = WebhookSql.Query(sql.ToString(), parameters);
            var byGuid = table.Rows.Cast<DataRow>().ToDictionary(r => (Guid)r["DeliveryGUID"], r => WebhookSql.GetInt(r, "DeliveryID"));
            ids.AddRange(guids.Select(g => byGuid[g]));
        }

        return ids;
    }

    public DeliveryState? Load(int deliveryId)
    {
        var table = WebhookSql.Query(
            $"""
            SELECT d.[DeliveryID], d.[DeliveryOutgoingWebhookID], d.[DeliveryMessageID], d.[DeliveryEnvelopeJson], d.[DeliverySequenceNumber],
                d.[DeliveryOrderingKey], d.[DeliveryStatus], d.[DeliveryAttemptCount], d.[DeliveryNextAttemptWhen], d.[DeliveryClaimedUntil],
                w.[OutgoingWebhookID], w.[OutgoingWebhookEnabled], w.[OutgoingWebhookEnabledEnvironment], w.[OutgoingWebhookStatus],
                w.[OutgoingWebhookBlockedDeliveryID], w.[OutgoingWebhookOrderingMode]
            FROM [{D}] d LEFT JOIN [{W}] w ON w.[OutgoingWebhookID] = d.[DeliveryOutgoingWebhookID]
            WHERE d.[DeliveryID] = @ID
            """,
            new SqlParameters().Set("@ID", deliveryId));
        if (table.Rows.Count == 0)
        {
            return null;
        }

        var row = table.Rows[0];
        bool exists = row["OutgoingWebhookID"] is not DBNull;

        return new DeliveryState(
            WebhookSql.GetInt(row, "DeliveryID"),
            WebhookSql.GetInt(row, "DeliveryOutgoingWebhookID"),
            WebhookSql.GetString(row, "DeliveryMessageID") ?? string.Empty,
            WebhookSql.GetString(row, "DeliveryEnvelopeJson") ?? string.Empty,
            WebhookSql.GetLong(row, "DeliverySequenceNumber"),
            WebhookSql.GetString(row, "DeliveryOrderingKey"),
            ParseEnum(WebhookSql.GetString(row, "DeliveryStatus"), WebhookDeliveryStatus.Pending),
            WebhookSql.GetInt(row, "DeliveryAttemptCount"),
            WebhookSql.GetDateTime(row, "DeliveryNextAttemptWhen"),
            WebhookSql.GetDateTime(row, "DeliveryClaimedUntil"),
            exists,
            exists && WebhookSql.GetBool(row, "OutgoingWebhookEnabled"),
            exists ? WebhookSql.GetString(row, "OutgoingWebhookEnabledEnvironment") : null,
            ParseEnum(exists ? WebhookSql.GetString(row, "OutgoingWebhookStatus") : null, OutgoingWebhookState.Active),
            exists ? WebhookSql.GetInt(row, "OutgoingWebhookBlockedDeliveryID") : 0,
            ParseEnum(exists ? WebhookSql.GetString(row, "OutgoingWebhookOrderingMode") : null, WebhookOrderingMode.StrictPerWebhook));
    }

    /// <summary>
    /// The conditional claim: the delivery is Pending (or its claim expired), due, its webhook is Active, and no older
    /// unfinished delivery of the same webhook (strict) or the same ordering key (per source object) exists.
    /// </summary>
    internal static string BuildClaimSql(WebhookOrderingMode mode) =>
        $"""
        UPDATE d SET
            d.[DeliveryStatus] = 'Sending',
            d.[DeliveryClaimedBy] = @Instance,
            d.[DeliveryClaimedUntil] = @Until,
            d.[DeliveryAttemptCount] = d.[DeliveryAttemptCount] + 1
        OUTPUT inserted.[DeliveryID], inserted.[DeliveryMessageID], inserted.[DeliveryEnvelopeJson], inserted.[DeliverySequenceNumber], inserted.[DeliveryOrderingKey], inserted.[DeliveryAttemptCount]
        FROM [{D}] d
        WHERE d.[DeliveryID] = @ID
            AND (d.[DeliveryStatus] = 'Pending' OR (d.[DeliveryStatus] = 'Sending' AND d.[DeliveryClaimedUntil] < @Now))
            AND (d.[DeliveryNextAttemptWhen] IS NULL OR d.[DeliveryNextAttemptWhen] <= @Now)
            AND EXISTS (SELECT 1 FROM [{W}] w WHERE w.[OutgoingWebhookID] = d.[DeliveryOutgoingWebhookID] AND w.[OutgoingWebhookStatus] = 'Active')
            AND NOT EXISTS (
                SELECT 1 FROM [{D}] o
                WHERE o.[DeliveryOutgoingWebhookID] = d.[DeliveryOutgoingWebhookID]
                    AND o.[DeliverySequenceNumber] < d.[DeliverySequenceNumber]
                    AND o.[DeliveryStatus] IN ({UNFINISHED_STATUSES}){(mode == WebhookOrderingMode.PerSourceObject ? "\n                AND o.[DeliveryOrderingKey] = d.[DeliveryOrderingKey]" : string.Empty)})
        """;

    public ClaimedDelivery? TryClaim(int deliveryId, WebhookOrderingMode mode, string instance, TimeSpan claimDuration)
    {
        var now = Now();
        var table = WebhookSql.Query(
            BuildClaimSql(mode),
            new SqlParameters().Set("@ID", deliveryId).Set("@Instance", instance).Set("@Now", now).Set("@Until", now + claimDuration));

        return table.Rows.Count == 0 ? null : ToClaimed(table.Rows[0]);
    }

    /// <summary>
    /// Claims up to <paramref name="max"/> due Pending deliveries that follow <paramref name="after"/> (strict order only), for a batch.
    /// </summary>
    public IReadOnlyList<ClaimedDelivery> ClaimFollowing(int webhookId, long after, int max, string instance, TimeSpan claimDuration)
    {
        if (max <= 0)
        {
            return [];
        }

        var now = Now();
        var table = WebhookSql.Query(
            $"""
            UPDATE d SET
                d.[DeliveryStatus] = 'Sending',
                d.[DeliveryClaimedBy] = @Instance,
                d.[DeliveryClaimedUntil] = @Until,
                d.[DeliveryAttemptCount] = d.[DeliveryAttemptCount] + 1
            OUTPUT inserted.[DeliveryID], inserted.[DeliveryMessageID], inserted.[DeliveryEnvelopeJson], inserted.[DeliverySequenceNumber], inserted.[DeliveryOrderingKey], inserted.[DeliveryAttemptCount]
            FROM [{D}] d
            WHERE d.[DeliveryID] IN (
                SELECT TOP (@Max) n.[DeliveryID] FROM [{D}] n
                WHERE n.[DeliveryOutgoingWebhookID] = @WebhookID AND n.[DeliveryStatus] = 'Pending' AND n.[DeliverySequenceNumber] > @After
                    AND (n.[DeliveryNextAttemptWhen] IS NULL OR n.[DeliveryNextAttemptWhen] <= @Now)
                ORDER BY n.[DeliverySequenceNumber])
                AND d.[DeliveryStatus] = 'Pending'
            """,
            new SqlParameters()
                .Set("@WebhookID", webhookId)
                .Set("@After", after)
                .Set("@Max", max)
                .Set("@Instance", instance)
                .Set("@Now", now)
                .Set("@Until", now + claimDuration));

        return [.. table.Rows.Cast<DataRow>().Select(ToClaimed).OrderBy(c => c.SequenceNumber)];
    }

    /// <summary>
    /// When the oldest older unfinished delivery that holds this one back is due; <see langword="null"/> when it is due now or none exists.
    /// </summary>
    public DateTime? GetBlockerDueTime(DeliveryState delivery)
    {
        string keyClause = delivery.OrderingMode == WebhookOrderingMode.PerSourceObject ? "AND o.[DeliveryOrderingKey] = @Key" : string.Empty;
        var table = WebhookSql.Query(
            $"""
            SELECT TOP 1 o.[DeliveryNextAttemptWhen], o.[DeliveryStatus], o.[DeliveryClaimedUntil] FROM [{D}] o
            WHERE o.[DeliveryOutgoingWebhookID] = @WebhookID AND o.[DeliverySequenceNumber] < @Sequence AND o.[DeliveryStatus] IN ({UNFINISHED_STATUSES}) {keyClause}
            ORDER BY o.[DeliverySequenceNumber]
            """,
            new SqlParameters().Set("@WebhookID", delivery.WebhookId).Set("@Sequence", delivery.SequenceNumber).Set("@Key", delivery.OrderingKey));
        if (table.Rows.Count == 0)
        {
            return null;
        }

        var row = table.Rows[0];

        return WebhookSql.GetString(row, "DeliveryStatus") == nameof(WebhookDeliveryStatus.Sending)
            ? WebhookSql.GetDateTime(row, "DeliveryClaimedUntil")
            : WebhookSql.GetDateTime(row, "DeliveryNextAttemptWhen");
    }

    /// <summary>
    /// The oldest Pending deliveries of a webhook (optionally of one ordering key), in sequence order.
    /// </summary>
    public IReadOnlyList<int> GetPendingIds(int webhookId, string? orderingKey, int max)
    {
        string keyClause = orderingKey is null ? string.Empty : "AND [DeliveryOrderingKey] = @Key";
        var table = WebhookSql.Query(
            $"SELECT TOP (@Max) [DeliveryID] FROM [{D}] WHERE [DeliveryOutgoingWebhookID] = @WebhookID AND [DeliveryStatus] = 'Pending' {keyClause} ORDER BY [DeliverySequenceNumber]",
            new SqlParameters().Set("@WebhookID", webhookId).Set("@Key", orderingKey).Set("@Max", max));

        return [.. table.Rows.Cast<DataRow>().Select(r => WebhookSql.GetInt(r, "DeliveryID"))];
    }

    public void MarkSucceeded(IEnumerable<int> deliveryIds, int statusCode) =>
        Update(deliveryIds, "[DeliveryStatus] = 'Succeeded', [DeliveryCompletedWhen] = @Now, [DeliveryLastStatusCode] = @Code, [DeliveryLastError] = NULL, [DeliveryClaimedBy] = NULL, [DeliveryClaimedUntil] = NULL, [DeliveryNextAttemptWhen] = NULL",
            new SqlParameters().Set("@Code", statusCode));

    public void MarkRetry(int deliveryId, DateTime nextAttempt, string? error, int? statusCode) =>
        Update([deliveryId], "[DeliveryStatus] = 'Pending', [DeliveryNextAttemptWhen] = @Next, [DeliveryLastError] = @Error, [DeliveryLastStatusCode] = @Code, [DeliveryClaimedBy] = NULL, [DeliveryClaimedUntil] = NULL",
            new SqlParameters().Set("@Next", nextAttempt).Set("@Error", error).Set("@Code", statusCode));

    public void MarkFailed(int deliveryId, string? error, int? statusCode) =>
        Update([deliveryId], "[DeliveryStatus] = 'Failed', [DeliveryCompletedWhen] = @Now, [DeliveryLastError] = @Error, [DeliveryLastStatusCode] = @Code, [DeliveryClaimedBy] = NULL, [DeliveryClaimedUntil] = NULL, [DeliveryNextAttemptWhen] = NULL",
            new SqlParameters().Set("@Error", error).Set("@Code", statusCode));

    /// <summary>
    /// Returns batch members that were sent with a failed head to Pending, without counting the attempt.
    /// </summary>
    public void Release(IEnumerable<int> deliveryIds) =>
        Update(deliveryIds, "[DeliveryStatus] = 'Pending', [DeliveryAttemptCount] = CASE WHEN [DeliveryAttemptCount] > 0 THEN [DeliveryAttemptCount] - 1 ELSE 0 END, [DeliveryClaimedBy] = NULL, [DeliveryClaimedUntil] = NULL", []);

    public void MarkDropped(IEnumerable<int> deliveryIds, string reason) =>
        Update(deliveryIds, "[DeliveryStatus] = 'Dropped', [DeliveryCompletedWhen] = @Now, [DeliveryLastError] = @Error, [DeliveryClaimedBy] = NULL, [DeliveryClaimedUntil] = NULL",
            new SqlParameters().Set("@Error", reason));

    /// <summary>
    /// Drops every unfinished delivery of a webhook (webhook disabled or deleted).
    /// </summary>
    public int DropUnfinished(int webhookId, string reason) =>
        WebhookSql.Execute(
            $"UPDATE [{D}] SET [DeliveryStatus] = 'Dropped', [DeliveryCompletedWhen] = @Now, [DeliveryLastError] = @Error, [DeliveryClaimedBy] = NULL, [DeliveryClaimedUntil] = NULL WHERE [DeliveryOutgoingWebhookID] = @WebhookID AND [DeliveryStatus] IN ('Pending', 'Sending', 'Failed')",
            new SqlParameters().Set("@WebhookID", webhookId).Set("@Now", Now()).Set("@Error", reason));

    /// <summary>
    /// Resets a finished delivery to Pending for another round of attempts. Returns false when it is not finished.
    /// </summary>
    public bool Reset(int deliveryId) =>
        WebhookSql.Execute(
            $"UPDATE [{D}] SET [DeliveryStatus] = 'Pending', [DeliveryAttemptCount] = 0, [DeliveryNextAttemptWhen] = NULL, [DeliveryCompletedWhen] = NULL, [DeliveryClaimedBy] = NULL, [DeliveryClaimedUntil] = NULL WHERE [DeliveryID] = @ID AND [DeliveryStatus] IN ('Failed', 'Skipped', 'Dropped', 'Succeeded')",
            new SqlParameters().Set("@ID", deliveryId)) > 0;

    /// <summary>
    /// Marks a Failed or Pending delivery Skipped. Returns false otherwise.
    /// </summary>
    public bool Skip(int deliveryId) =>
        WebhookSql.Execute(
            $"UPDATE [{D}] SET [DeliveryStatus] = 'Skipped', [DeliveryCompletedWhen] = @Now, [DeliveryClaimedBy] = NULL, [DeliveryClaimedUntil] = NULL, [DeliveryNextAttemptWhen] = NULL WHERE [DeliveryID] = @ID AND [DeliveryStatus] IN ('Failed', 'Pending')",
            new SqlParameters().Set("@ID", deliveryId).Set("@Now", Now())) > 0;

    public void RecordWebhookSuccess(int webhookId) =>
        UpdateWebhook(webhookId, "[OutgoingWebhookFailureCount] = 0, [OutgoingWebhookLastDeliveryWhen] = @Now, [OutgoingWebhookLastDeliveryStatus] = 'Succeeded'", []);

    public void RecordWebhookFailure(int webhookId) =>
        UpdateWebhook(webhookId, "[OutgoingWebhookFailureCount] = ISNULL([OutgoingWebhookFailureCount], 0) + 1, [OutgoingWebhookLastDeliveryWhen] = @Now, [OutgoingWebhookLastDeliveryStatus] = 'Failed'", []);

    public void BlockWebhook(int webhookId, int deliveryId) =>
        UpdateWebhook(webhookId, "[OutgoingWebhookStatus] = 'Blocked', [OutgoingWebhookBlockedDeliveryID] = @DeliveryID", new SqlParameters().Set("@DeliveryID", deliveryId));

    /// <summary>
    /// Sets the webhook Active when <paramref name="deliveryId"/> is the one that blocked it (or any Blocked webhook when null).
    /// </summary>
    public bool UnblockWebhook(int webhookId, int? deliveryId) =>
        WebhookSql.Execute(
            $"UPDATE [{W}] SET [OutgoingWebhookStatus] = 'Active', [OutgoingWebhookBlockedDeliveryID] = NULL, [OutgoingWebhookFailureCount] = 0 WHERE [OutgoingWebhookID] = @ID AND [OutgoingWebhookStatus] = 'Blocked'"
                + (deliveryId is null ? string.Empty : " AND [OutgoingWebhookBlockedDeliveryID] = @DeliveryID"),
            new SqlParameters().Set("@ID", webhookId).Set("@DeliveryID", deliveryId)) > 0;

    private void Update(IEnumerable<int> deliveryIds, string setClause, SqlParameters parameters)
    {
        var ids = deliveryIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return;
        }

        parameters.Set("@Now", Now());
        var names = new List<string>(ids.Count);
        for (int i = 0; i < ids.Count; i++)
        {
            names.Add($"@D{i}");
            parameters.Set($"@D{i}", ids[i]);
        }

        WebhookSql.Execute($"UPDATE [{D}] SET {setClause} WHERE [DeliveryID] IN ({string.Join(", ", names)})", parameters);
    }

    private void UpdateWebhook(int webhookId, string setClause, SqlParameters parameters) =>
        WebhookSql.Execute(
            $"UPDATE [{W}] SET {setClause} WHERE [OutgoingWebhookID] = @WebhookID",
            parameters.Set("@WebhookID", webhookId).Set("@Now", Now()));

    private static ClaimedDelivery ToClaimed(DataRow row) =>
        new(
            WebhookSql.GetInt(row, "DeliveryID"),
            WebhookSql.GetString(row, "DeliveryMessageID") ?? string.Empty,
            WebhookSql.GetString(row, "DeliveryEnvelopeJson") ?? string.Empty,
            WebhookSql.GetLong(row, "DeliverySequenceNumber"),
            WebhookSql.GetString(row, "DeliveryOrderingKey"),
            WebhookSql.GetInt(row, "DeliveryAttemptCount"));

    private static TEnum ParseEnum<TEnum>(string? value, TEnum fallback)
        where TEnum : struct, Enum =>
        Enum.TryParse<TEnum>(value, true, out var result) ? result : fallback;
}
#pragma warning restore S2325
