using System.Data;
using System.Globalization;

using CMS.DataEngine;

using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Incoming.Pipeline;
using Kentico.Xperience.Labs.Webhooks.Admin.Logging;
using Kentico.Xperience.Labs.Webhooks.Admin.Transport;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Shared;

using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Operations;

/// <summary>
/// Dashboard period: the last 24 hours by hour, or the last 7 days by day.
/// </summary>
public enum WebhookDashboardRange
{
    /// <summary>Last 24 hours, hourly.</summary>
    Day = 0,

    /// <summary>Last 7 days, daily.</summary>
    Week = 1,
}

/// <summary>
/// Filter of the dashboard (sent by the client).
/// </summary>
public sealed class WebhookDashboardFilter
{
    /// <summary>Period.</summary>
    public WebhookDashboardRange Range { get; set; }

    /// <summary>One webhook (<c>Outgoing:5</c>, <c>Incoming:3</c>), or empty for all.</summary>
    public string? Webhook { get; set; }
}

/// <summary>Calls per period bucket.</summary>
public sealed record WebhookDashboardSeries(IReadOnlyList<string> Labels, IReadOnlyList<int> Succeeded, IReadOnlyList<int> Failed, IReadOnlyList<int> Other);

/// <summary>Calls of one webhook in the period.</summary>
public sealed record WebhookDashboardWebhookRow(string Key, string Name, string Direction, int Calls, int Failures, string? LastCall, string? Path);

/// <summary>A Blocked outgoing webhook.</summary>
public sealed record WebhookDashboardBlockedWebhook(string Name, string Path, string? CallLogPath, int BlockedDeliveryId);

/// <summary>A webhook to filter by.</summary>
public sealed record WebhookDashboardOption(string Key, string Name);

/// <summary>Transport and background workers.</summary>
public sealed record WebhookDashboardTransport(
    string Configured,
    string Effective,
    string Reason,
    bool IsAutoFallback,
    string Environment,
    bool SenderEnabled,
    bool WorkerEnabled,
    bool EndpointMapped);

/// <summary>Deliveries and queue counts. Queue counts are <see langword="null"/> for a custom transport.</summary>
public sealed record WebhookDashboardQueues(
    int PendingDeliveries,
    int HeldDeliveries,
    long? OutboxMessages,
    long? OutboxDeadLetters,
    long? InboxMessages,
    long? InboxDeadLetters);

/// <summary>
/// Everything the dashboard shows.
/// </summary>
public sealed record WebhookDashboardData(
    string Range,
    string? Webhook,
    WebhookDashboardSeries Series,
    int TotalCalls,
    int TotalFailures,
    IReadOnlyList<WebhookDashboardWebhookRow> Webhooks,
    IReadOnlyList<WebhookDashboardBlockedWebhook> Blocked,
    int DisabledHere,
    IReadOnlyList<WebhookDashboardOption> WebhookOptions,
    WebhookDashboardTransport Transport,
    WebhookDashboardQueues Queues,
    string UpdatedAt);

/// <summary>
/// Pure helpers of the dashboard (unit tested).
/// </summary>
internal static class WebhookDashboardBuckets
{
    /// <summary>
    /// Start of each bucket, oldest first: 24 hours ending with the current hour, or 7 days ending today.
    /// </summary>
    public static IReadOnlyList<DateTime> Starts(DateTime now, WebhookDashboardRange range) => range == WebhookDashboardRange.Week
        ? [.. Enumerable.Range(0, 7).Select(i => now.Date.AddDays(i - 6))]
        : [.. Enumerable.Range(0, 24).Select(i => new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0, now.Kind).AddHours(i - 23))];

    public static string Label(DateTime start, WebhookDashboardRange range) =>
        range == WebhookDashboardRange.Week
            ? start.ToString("MMM d", CultureInfo.InvariantCulture)
            : start.ToString("HH:00", CultureInfo.InvariantCulture);

    /// <summary>
    /// Status group of a call: succeeded, failed (failed or rejected), or other (duplicate, rate limited).
    /// </summary>
    public static int Group(string? status) => status switch
    {
        nameof(WebhookCallStatus.Succeeded) => 0,
        nameof(WebhookCallStatus.Failed) or nameof(WebhookCallStatus.Rejected) => 1,
        _ => 2,
    };

    /// <summary>
    /// Fills the series from (bucket start, status, count) rows; rows outside the buckets are ignored.
    /// </summary>
    public static WebhookDashboardSeries Fill(IReadOnlyList<DateTime> starts, WebhookDashboardRange range, IEnumerable<(DateTime Bucket, string? Status, int Count)> rows)
    {
        var index = starts.Select((start, i) => (start, i)).ToDictionary(x => x.start, x => x.i);
        int[][] values = [new int[starts.Count], new int[starts.Count], new int[starts.Count]];
        foreach (var (bucket, status, count) in rows)
        {
            if (index.TryGetValue(bucket, out int i))
            {
                values[Group(status)][i] += count;
            }
        }

        return new WebhookDashboardSeries([.. starts.Select(s => Label(s, range))], values[0], values[1], values[2]);
    }

    /// <summary>
    /// Parses a webhook key (<c>Outgoing:5</c>); <see langword="null"/> when empty or invalid.
    /// </summary>
    public static (WebhookCallDirection Direction, int Id)? ParseKey(string? key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return null;
        }

        string[] parts = key.Split(':');
        return parts.Length == 2
            && Enum.TryParse<WebhookCallDirection>(parts[0], false, out var direction)
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int id)
            ? (direction, id)
            : null;
    }

    public static string Key(WebhookCallDirection direction, int id) => string.Create(CultureInfo.InvariantCulture, $"{direction}:{id}");

    /// <summary>
    /// Combines the rows of deleted webhooks (no <see cref="WebhookDashboardWebhookRow.Path"/>) into one row per direction,
    /// so webhooks deleted within the period don't crowd out existing ones.
    /// </summary>
    public static IEnumerable<WebhookDashboardWebhookRow> MergeDeleted(IEnumerable<WebhookDashboardWebhookRow> rows)
    {
        var list = rows.ToList();
        var deleted = list
            .Where(r => r.Path is null)
            .GroupBy(r => r.Direction)
            .Select(g => new WebhookDashboardWebhookRow(
                $"{g.Key}:deleted",
                g.Count() == 1 ? g.Single().Name : string.Create(CultureInfo.InvariantCulture, $"Deleted webhooks ({g.Count()})"),
                g.Key,
                g.Sum(r => r.Calls),
                g.Sum(r => r.Failures),
                // yyyy-MM-dd HH:mm sorts as text
                g.Max(r => r.LastCall),
                null));

        return list.Where(r => r.Path is not null).Concat(deleted);
    }
}

/// <summary>
/// Reads the dashboard data: calls and failures over time (call log), per webhook, Blocked webhooks, pending deliveries,
/// queue counts, and the transport in use.
/// </summary>
internal sealed class WebhookDashboardService(
    IInfoProvider<OutgoingWebhookInfo> outgoingProvider,
    IInfoProvider<IncomingWebhookInfo> incomingProvider,
    IWebhookOutbox outbox,
    IWebhookInbox inbox,
    WebhookTransportProvider transport,
    IncomingWebhookEndpointState endpointState,
    IOptionsMonitor<KenticoLabsWebhooksOptions> options,
    TimeProvider timeProvider,
    IWebhooksEventLogger logger)
{
    // Rows of the calls-per-webhook table.
    private const int MAX_WEBHOOK_ROWS = 25;

    public async Task<WebhookDashboardData> GetAsync(WebhookDashboardFilter filter, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);

        var settings = options.CurrentValue;
        string environment = settings.EnvironmentName ?? string.Empty;
        var now = timeProvider.GetLocalNow().DateTime;
        var starts = WebhookDashboardBuckets.Starts(now, filter.Range);
        var from = starts[0];
        var key = WebhookDashboardBuckets.ParseKey(filter.Webhook);

        var outgoing = (await outgoingProvider.Get()
            .Columns(nameof(OutgoingWebhookInfo.OutgoingWebhookID), nameof(OutgoingWebhookInfo.OutgoingWebhookName), nameof(OutgoingWebhookInfo.OutgoingWebhookStatus),
                nameof(OutgoingWebhookInfo.OutgoingWebhookBlockedDeliveryID), nameof(OutgoingWebhookInfo.OutgoingWebhookEnabled), nameof(OutgoingWebhookInfo.OutgoingWebhookEnabledEnvironment))
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken)).ToList();
        var incoming = (await incomingProvider.Get()
            .Columns(nameof(IncomingWebhookInfo.IncomingWebhookID), nameof(IncomingWebhookInfo.IncomingWebhookName), nameof(IncomingWebhookInfo.IncomingWebhookEnabled), nameof(IncomingWebhookInfo.IncomingWebhookEnabledEnvironment))
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken)).ToList();

        var names = outgoing.ToDictionary(w => WebhookDashboardBuckets.Key(WebhookCallDirection.Outgoing, w.OutgoingWebhookID), w => w.OutgoingWebhookName)
            .Concat(incoming.ToDictionary(w => WebhookDashboardBuckets.Key(WebhookCallDirection.Incoming, w.IncomingWebhookID), w => w.IncomingWebhookName))
            .ToDictionary(p => p.Key, p => p.Value);

        var series = WebhookDashboardBuckets.Fill(starts, filter.Range, ReadBuckets(from, filter.Range, key));
        var rows = ReadPerWebhook(from, names);

        var blocked = outgoing
            .Where(w => string.Equals(w.OutgoingWebhookStatus, nameof(OutgoingWebhookState.Blocked), StringComparison.OrdinalIgnoreCase))
            .OrderBy(w => w.OutgoingWebhookName, StringComparer.OrdinalIgnoreCase)
            .Select(w => new WebhookDashboardBlockedWebhook(
                w.OutgoingWebhookName,
                WebhookAdminPaths.OutgoingWebhook(w.OutgoingWebhookID),
                FindBlockingCallLogId(w.OutgoingWebhookID, w.OutgoingWebhookBlockedDeliveryID) is int callLogId and > 0 ? WebhookAdminPaths.CallLogEntry(callLogId) : null,
                w.OutgoingWebhookBlockedDeliveryID))
            .ToList();

        int disabledHere = outgoing.Count(w => w.OutgoingWebhookEnabled && !WebhookListingCells.IsEnabledHere(true, w.OutgoingWebhookEnabledEnvironment, environment))
            + incoming.Count(w => w.IncomingWebhookEnabled && !WebhookListingCells.IsEnabledHere(true, w.IncomingWebhookEnabledEnvironment, environment));

        var resolution = transport.Resolution;
        var transportInfo = new WebhookDashboardTransport(
            resolution.Configured.ToString(),
            resolution.Effective.ToString(),
            resolution.Reason,
            resolution.IsAutoFallback,
            environment,
            settings.Sender.Enabled,
            settings.Incoming.WorkerEnabled,
            endpointState.IsMapped);

        var webhookOptions = names
            .OrderBy(p => p.Key.StartsWith(nameof(WebhookCallDirection.Outgoing), StringComparison.Ordinal) ? 0 : 1)
            .ThenBy(p => p.Value, StringComparer.OrdinalIgnoreCase)
            .Select(p => new WebhookDashboardOption(p.Key, $"{p.Value} ({(p.Key.StartsWith(nameof(WebhookCallDirection.Outgoing), StringComparison.Ordinal) ? "outgoing" : "incoming")})"))
            .ToList();

        return new WebhookDashboardData(
            filter.Range == WebhookDashboardRange.Week ? "week" : "day",
            key is null ? null : filter.Webhook,
            series,
            series.Succeeded.Sum() + series.Failed.Sum() + series.Other.Sum(),
            series.Failed.Sum(),
            rows,
            blocked,
            disabledHere,
            webhookOptions,
            transportInfo,
            await ReadQueuesAsync(cancellationToken),
            timeProvider.GetUtcNow().ToString("O", CultureInfo.InvariantCulture));
    }

    private static IEnumerable<(DateTime, string?, int)> ReadBuckets(DateTime from, WebhookDashboardRange range, (WebhookCallDirection Direction, int Id)? key)
    {
        string unit = range == WebhookDashboardRange.Week ? "day" : "hour";
        string webhookClause = key is null ? string.Empty : "AND [CallLogDirection] = @Direction AND [CallLogWebhookID] = @WebhookID";
        var table = WebhookSql.Query(
            $"""
            SELECT DATEADD({unit}, DATEDIFF({unit}, 0, [CallLogCreatedWhen]), 0) AS [Bucket], [CallLogStatus], COUNT(*) AS [Calls]
            FROM [KenticoLabsWebhooks_CallLog]
            WHERE [CallLogCreatedWhen] >= @From {webhookClause}
            GROUP BY DATEADD({unit}, DATEDIFF({unit}, 0, [CallLogCreatedWhen]), 0), [CallLogStatus]
            """,
            new SqlParameters().Set("@From", from).Set("@Direction", key?.Direction.ToString()).Set("@WebhookID", key?.Id));

        return table.Rows.Cast<DataRow>()
            .Select(r => (WebhookSql.GetDateTime(r, "Bucket") ?? DateTime.MinValue, WebhookSql.GetString(r, "CallLogStatus"), WebhookSql.GetInt(r, "Calls")))
            .ToList();
    }

    private static List<WebhookDashboardWebhookRow> ReadPerWebhook(DateTime from, Dictionary<string, string> names)
    {
        var table = WebhookSql.Query(
            """
            SELECT [CallLogDirection], [CallLogWebhookID], COUNT(*) AS [Calls],
                SUM(CASE WHEN [CallLogStatus] IN ('Failed', 'Rejected') THEN 1 ELSE 0 END) AS [Failures],
                MAX([CallLogCreatedWhen]) AS [LastCall]
            FROM [KenticoLabsWebhooks_CallLog]
            WHERE [CallLogCreatedWhen] >= @From
            GROUP BY [CallLogDirection], [CallLogWebhookID]
            """,
            new SqlParameters().Set("@From", from));

        var rows = table.Rows.Cast<DataRow>()
            .Select(r =>
            {
                var direction = Enum.TryParse<WebhookCallDirection>(WebhookSql.GetString(r, "CallLogDirection"), out var d) ? d : WebhookCallDirection.Outgoing;
                int id = WebhookSql.GetInt(r, "CallLogWebhookID");
                string key = WebhookDashboardBuckets.Key(direction, id);
                bool exists = names.TryGetValue(key, out string? name);
                return new WebhookDashboardWebhookRow(
                    key,
                    exists ? name! : $"Deleted webhook ({id})",
                    direction == WebhookCallDirection.Outgoing ? "Outgoing" : "Incoming",
                    WebhookSql.GetInt(r, "Calls"),
                    WebhookSql.GetInt(r, "Failures"),
                    WebhookSql.GetDateTime(r, "LastCall")?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                    exists ? WebhookAdminPaths.Webhook(direction, id) : null);
            });

        // Existing webhooks first (deleted ones keep their calls until the retention ends, merged per direction), then by failures and calls
        return WebhookDashboardBuckets.MergeDeleted(rows)
            .OrderBy(r => r.Path is null)
            .ThenByDescending(r => r.Failures)
            .ThenByDescending(r => r.Calls)
            .Take(MAX_WEBHOOK_ROWS)
            .ToList();
    }

    private static int FindBlockingCallLogId(int webhookId, int deliveryId)
    {
        if (deliveryId <= 0)
        {
            return 0;
        }

        var table = WebhookSql.Query(
            "SELECT TOP 1 [CallLogID] FROM [KenticoLabsWebhooks_CallLog] WHERE [CallLogDirection] = 'Outgoing' AND [CallLogWebhookID] = @WebhookID AND [CallLogDeliveryID] = @DeliveryID ORDER BY [CallLogID] DESC",
            new SqlParameters().Set("@WebhookID", webhookId).Set("@DeliveryID", deliveryId));

        return table.Rows.Count == 0 ? 0 : WebhookSql.GetInt(table.Rows[0], "CallLogID");
    }

    private async Task<WebhookDashboardQueues> ReadQueuesAsync(CancellationToken cancellationToken)
    {
        var table = WebhookSql.Query(
            $"""
            SELECT COUNT(*) AS [Pending], SUM(CASE WHEN w.[OutgoingWebhookStatus] = 'Blocked' THEN 1 ELSE 0 END) AS [Held]
            FROM [{WebhookSql.DELIVERY_TABLE}] d LEFT JOIN [{WebhookSql.OUTGOING_WEBHOOK_TABLE}] w ON w.[OutgoingWebhookID] = d.[DeliveryOutgoingWebhookID]
            WHERE d.[DeliveryStatus] IN ('Pending', 'Sending')
            """,
            []);
        int pending = table.Rows.Count == 0 ? 0 : WebhookSql.GetInt(table.Rows[0], "Pending");
        int held = table.Rows.Count == 0 ? 0 : WebhookSql.GetInt(table.Rows[0], "Held");

        var outboxCounts = await CountAsync(outbox as IWebhookQueueInspector, cancellationToken);
        var inboxCounts = await CountAsync(inbox as IWebhookQueueInspector, cancellationToken);

        return new WebhookDashboardQueues(pending, held, outboxCounts?.Messages, outboxCounts?.DeadLetters, inboxCounts?.Messages, inboxCounts?.DeadLetters);
    }

    private async Task<WebhookQueueCounts?> CountAsync(IWebhookQueueInspector? inspector, CancellationToken cancellationToken)
    {
        if (inspector is null)
        {
            return null;
        }

        try
        {
            return await inspector.GetCountsAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogException("QUEUE_COUNT_FAILED", ex, $"Could not count the messages of queue '{inspector.QueueName}'.");
            return null;
        }
    }
}

/// <summary>
/// Paths of the application's pages relative to the administration root (for <c>IPageLinkGenerator</c>-style client links).
/// </summary>
internal static class WebhookAdminPaths
{
    private const string APP = "/" + UIPages.WebhooksApplicationPage.SLUG;

    public static string OutgoingWebhook(int id) => string.Create(CultureInfo.InvariantCulture, $"{APP}/{UIPages.Outgoing.OutgoingWebhookListingPage.SLUG}/{id}/general");

    public static string IncomingWebhook(int id) => string.Create(CultureInfo.InvariantCulture, $"{APP}/{UIPages.Incoming.IncomingWebhookListingPage.SLUG}/{id}/general");

    public static string Webhook(WebhookCallDirection direction, int id) =>
        direction == WebhookCallDirection.Outgoing ? OutgoingWebhook(id) : IncomingWebhook(id);

    public static string CallLogEntry(int id) => string.Create(CultureInfo.InvariantCulture, $"{APP}/{UIPages.CallLog.CallLogListingPage.SLUG}/{id}");

    public static string CallLog => $"{APP}/{UIPages.CallLog.CallLogListingPage.SLUG}";
}
