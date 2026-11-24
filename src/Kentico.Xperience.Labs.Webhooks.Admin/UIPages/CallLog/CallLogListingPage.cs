using System.Globalization;

using CMS.DataEngine;
using CMS.Helpers;
using CMS.Membership;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.Filters;
using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Admin.Base.Forms;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Operations;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages.CallLog;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Shared;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

[assembly: UIPage(
    parentType: typeof(WebhooksApplicationPage),
    slug: CallLogListingPage.SLUG,
    uiPageType: typeof(CallLogListingPage),
    name: "Call log",
    templateName: TemplateNames.LISTING,
    order: WebhooksNavigationOrder.CALL_LOG,
    Icon = Icons.ListBullets)]

namespace Kentico.Xperience.Labs.Webhooks.Admin.UIPages.CallLog;

/// <summary>
/// Calls of every webhook, both directions, newest first; filter by direction, status, webhook, and period.
/// A row opens <see cref="CallLogDetailPage"/>.
/// </summary>
[UIEvaluatePermission(SystemPermissions.VIEW)]
internal sealed class CallLogListingPage(
    IOptions<KenticoLabsWebhooksOptions> options,
    WebhookCallLogNames names,
    WebhookAdminLinks links,
    IHttpContextAccessor httpContextAccessor) : ListingPage
{
    public const string SLUG = "call-log";

    protected override string ObjectType => CallLogInfo.OBJECT_TYPE;

    public override async Task ConfigurePage()
    {
        links.Remember(httpContextAccessor.HttpContext);
        var webhookNames = await names.Load();

        PageConfiguration.Caption = "Call log";
        PageConfiguration.Callouts =
        [
            new CalloutConfiguration
            {
                Content = $"Calls are kept for {options.Value.CallLogRetentionDays} days. Successful calls keep a summary; failed calls keep the redacted request and response. Select a call for details, replay, and skip.",
                Type = CalloutType.QuickTip,
                Placement = CalloutPlacement.OnDesk,
            },
        ];

        PageConfiguration.ColumnConfigurations
            .AddColumn(nameof(CallLogInfo.CallLogCreatedWhen), "When", defaultSortDirection: SortTypeEnum.Desc, minWidth: 16, maxWidth: 16,
                formatter: (value, _) => WebhookChangeHistoryListingPage.FormatDate(value))
            .AddColumn(nameof(CallLogInfo.CallLogWebhookID), "Webhook", sortable: false, minWidth: 18,
                formatter: (value, row) => webhookNames.Name(
                    ValidationHelper.GetString(row[nameof(CallLogInfo.CallLogDirection)], string.Empty),
                    ValidationHelper.GetInteger(value, 0)))
            .AddColumn(nameof(CallLogInfo.CallLogDirection), "Direction", minWidth: 9, maxWidth: 9)
            .AddComponentColumn(nameof(CallLogInfo.CallLogStatus), NamedComponentCellComponentNames.SIMPLE_STATUS_COMPONENT, "Status", minWidth: 13, maxWidth: 13,
                modelRetriever: (value, _) => WebhookListingCells.CallStatus(ValidationHelper.GetString(value, string.Empty)))
            .AddColumn(nameof(CallLogInfo.CallLogHttpStatusCode), "HTTP", minWidth: 6, maxWidth: 6,
                formatter: (value, _) => ValidationHelper.GetInteger(value, 0) is int code and > 0 ? code.ToString(CultureInfo.InvariantCulture) : string.Empty)
            .AddColumn(nameof(CallLogInfo.CallLogAttemptNumber), "Attempt", minWidth: 7, maxWidth: 7)
            .AddColumn(nameof(CallLogInfo.CallLogMessageID), "Message ID", searchable: true, visible: false)
            .AddColumn(nameof(CallLogInfo.CallLogError), "Error", sortable: false, minWidth: 16,
                formatter: (value, _) => TextHelper.LimitLength(ValidationHelper.GetString(value, string.Empty), 120));

        PageConfiguration.FilterConfiguration.FormModel = new CallLogListingFilter();
        PageConfiguration.AddEditRowAction<CallLogDetailPage>();

        await base.ConfigurePage();
    }
}

/// <summary>
/// Filter of the call log listing.
/// </summary>
internal sealed class CallLogListingFilter
{
    [DropDownComponent(Label = "Direction", Placeholder = "Any", Options = "Outgoing;Outgoing\r\nIncoming;Incoming", Order = 10)]
    [FilterCondition(ColumnName = nameof(CallLogInfo.CallLogDirection))]
    public string? Direction { get; set; }

    [DropDownComponent(Label = "Status", Placeholder = "Any", Options = "Succeeded;Succeeded\r\nFailed;Failed\r\nRejected;Rejected\r\nDuplicate;Duplicate\r\nRateLimited;Rate limited", Order = 20)]
    [FilterCondition(ColumnName = nameof(CallLogInfo.CallLogStatus))]
    public string? Status { get; set; }

    [DropDownComponent(Label = "Webhook", Placeholder = "Any", DataProviderType = typeof(CallLogWebhookOptionsProvider), Order = 30)]
    [FilterCondition(BuilderType = typeof(CallLogWebhookWhereConditionBuilder), ColumnName = nameof(CallLogInfo.CallLogWebhookID))]
    public string? Webhook { get; set; }

    [DropDownComponent(Label = "Period", Placeholder = "Any time", Options = "1h;Last hour\r\n24h;Last 24 hours\r\n7d;Last 7 days", Order = 40)]
    [FilterCondition(BuilderType = typeof(CallLogPeriodWhereConditionBuilder), ColumnName = nameof(CallLogInfo.CallLogCreatedWhen))]
    public string? Period { get; set; }
}

/// <summary>
/// Webhook filter: <c>Outgoing:5</c> → direction and webhook ID.
/// </summary>
internal sealed class CallLogWebhookWhereConditionBuilder : IWhereConditionBuilder
{
    public Task<IWhereCondition> Build(string columnName, object value)
    {
        var condition = new WhereCondition();
        if (WebhookDashboardBuckets.ParseKey(value as string) is { } key)
        {
            condition
                .WhereEquals(nameof(CallLogInfo.CallLogDirection), key.Direction.ToString())
                .WhereEquals(nameof(CallLogInfo.CallLogWebhookID), key.Id);
        }

        return Task.FromResult<IWhereCondition>(condition);
    }
}

/// <summary>
/// Period filter: <c>1h</c>, <c>24h</c>, <c>7d</c> → calls since then (server local time, as stored).
/// </summary>
internal sealed class CallLogPeriodWhereConditionBuilder(TimeProvider timeProvider) : IWhereConditionBuilder
{
    public Task<IWhereCondition> Build(string columnName, object value)
    {
        var condition = new WhereCondition();
        if (Period(value as string) is { } period)
        {
            condition.WhereGreaterOrEquals(columnName, timeProvider.GetLocalNow().DateTime - period);
        }

        return Task.FromResult<IWhereCondition>(condition);
    }

    internal static TimeSpan? Period(string? value) => value switch
    {
        "1h" => TimeSpan.FromHours(1),
        "24h" => TimeSpan.FromHours(24),
        "7d" => TimeSpan.FromDays(7),
        _ => null,
    };
}

/// <summary>
/// Every webhook, outgoing first (filter options).
/// </summary>
internal sealed class CallLogWebhookOptionsProvider(WebhookCallLogNames names) : IDropDownOptionsProvider
{
    public async Task<IEnumerable<DropDownOptionItem>> GetOptionItems() =>
        (await names.Load()).Options.Select(o => new DropDownOptionItem { Value = o.Key, Text = o.Name });
}

/// <summary>
/// Webhook names for call log rows (the call log stores only direction and ID).
/// </summary>
internal sealed class WebhookCallLogNames(IInfoProvider<OutgoingWebhookInfo> outgoingProvider, IInfoProvider<IncomingWebhookInfo> incomingProvider)
{
    public async Task<WebhookNameLookup> Load()
    {
        var outgoing = await outgoingProvider.Get()
            .Columns(nameof(OutgoingWebhookInfo.OutgoingWebhookID), nameof(OutgoingWebhookInfo.OutgoingWebhookName))
            .GetEnumerableTypedResultAsync();
        var incoming = await incomingProvider.Get()
            .Columns(nameof(IncomingWebhookInfo.IncomingWebhookID), nameof(IncomingWebhookInfo.IncomingWebhookName))
            .GetEnumerableTypedResultAsync();

        return new WebhookNameLookup(
            outgoing.ToDictionary(w => w.OutgoingWebhookID, w => w.OutgoingWebhookName),
            incoming.ToDictionary(w => w.IncomingWebhookID, w => w.IncomingWebhookName));
    }
}

/// <summary>
/// Names of outgoing and incoming webhooks by ID.
/// </summary>
internal sealed record WebhookNameLookup(IReadOnlyDictionary<int, string> Outgoing, IReadOnlyDictionary<int, string> Incoming)
{
    public string Name(string direction, int id)
    {
        var names = direction == nameof(WebhookCallDirection.Incoming) ? Incoming : Outgoing;
        return names.TryGetValue(id, out string? name) ? name : string.Create(CultureInfo.InvariantCulture, $"Deleted webhook ({id})");
    }

    public IEnumerable<WebhookDashboardOption> Options =>
        Outgoing.OrderBy(p => p.Value, StringComparer.OrdinalIgnoreCase)
            .Select(p => new WebhookDashboardOption(WebhookDashboardBuckets.Key(WebhookCallDirection.Outgoing, p.Key), $"{p.Value} (outgoing)"))
            .Concat(Incoming.OrderBy(p => p.Value, StringComparer.OrdinalIgnoreCase)
                .Select(p => new WebhookDashboardOption(WebhookDashboardBuckets.Key(WebhookCallDirection.Incoming, p.Key), $"{p.Value} (incoming)")));
}
