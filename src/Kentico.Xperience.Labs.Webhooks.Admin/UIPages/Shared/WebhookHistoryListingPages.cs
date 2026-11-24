using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

using CMS.Helpers;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Labs.Webhooks.Admin.ChangeHistory;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;

using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Shared;

/// <summary>
/// Change history of one webhook, newest first: user, action, time, and field changes (secrets shown only as changed).
/// </summary>
internal abstract partial class WebhookChangeHistoryListingPage : ListingPage
{
    private const int MAX_VALUE_LENGTH = 80;

    protected override string ObjectType => ChangeHistoryInfo.OBJECT_TYPE;

    /// <summary>
    /// Webhook type of the listed history.
    /// </summary>
    protected abstract WebhookKind Kind { get; }

    /// <summary>
    /// ID of the webhook (page parameter of the edit section).
    /// </summary>
    protected abstract int WebhookId { get; }

    /// <summary>
    /// Column name prefix removed from field names (for example <c>OutgoingWebhook</c>).
    /// </summary>
    protected abstract string ColumnPrefix { get; }

    public override Task ConfigurePage()
    {
        PageConfiguration.Caption = "Change history";
        PageConfiguration.QueryModifiers.AddModifier((query, _) => query
            .WhereEquals(nameof(ChangeHistoryInfo.ChangeHistoryWebhookType), Kind.ToString())
            .WhereEquals(nameof(ChangeHistoryInfo.ChangeHistoryWebhookID), WebhookId));

        PageConfiguration.ColumnConfigurations
            .AddColumn(nameof(ChangeHistoryInfo.ChangeHistoryCreatedWhen), "When", defaultSortDirection: SortTypeEnum.Desc, minWidth: 16, maxWidth: 16,
                formatter: (value, _) => FormatDate(value))
            .AddColumn(nameof(ChangeHistoryInfo.ChangeHistoryUserName), "User", searchable: true, minWidth: 12, maxWidth: 15)
            .AddColumn(nameof(ChangeHistoryInfo.ChangeHistoryAction), "Action", minWidth: 13, maxWidth: 13,
                formatter: (value, _) => FormatAction(ValidationHelper.GetString(value, string.Empty)))
            .AddColumn(nameof(ChangeHistoryInfo.ChangeHistoryChangesJson), "Changes", sortable: false, minWidth: 30,
                formatter: (value, _) => FormatChanges(ValidationHelper.GetString(value, string.Empty), ColumnPrefix));

        return base.ConfigurePage();
    }

    internal static string FormatAction(string action) => action switch
    {
        nameof(WebhookChangeAction.SecretRotated) => "Secret changed",
        _ => action,
    };

    /// <summary>
    /// "Target URL: a → b; Signing secret: changed".
    /// </summary>
    internal static string FormatChanges(string json, string columnPrefix)
    {
        IReadOnlyList<WebhookFieldChange> changes;
        try
        {
            changes = WebhookChangeDiffBuilder.FromJson(json);
        }
        catch (System.Text.Json.JsonException)
        {
            return string.Empty;
        }

        // Secret columns (value, previous value, hint, dates) collapse into one "changed" entry per secret.
        var secrets = changes.Where(c => c.Secret)
            .Select(c => SecretName(FieldName(c.Field, columnPrefix)))
            .Distinct(StringComparer.Ordinal)
            .Select(name => $"{name}: changed");

        var fields = changes.Where(c => !c.Secret).Select(c =>
        {
            string field = FieldName(c.Field, columnPrefix);
            return string.IsNullOrEmpty(c.Before)
                ? $"{field}: {Value(c.After)}"
                : $"{field}: {Value(c.Before)} → {Value(c.After)}";
        });

        return string.Join("; ", secrets.Concat(fields));
    }

    /// <summary>
    /// "Signing secret previous expires when" → "Signing secret"; "API key hash" → "API key".
    /// </summary>
    internal static string SecretName(string fieldName) =>
        ((string[])["Signing secret", "API key", "Target credential"])
            .FirstOrDefault(name => fieldName.StartsWith(name, StringComparison.OrdinalIgnoreCase))
        ?? fieldName;

    /// <summary>
    /// <c>OutgoingWebhookTargetUrl</c> → <c>Target URL</c>.
    /// </summary>
    internal static string FieldName(string column, string columnPrefix)
    {
        string name = column.StartsWith(columnPrefix, StringComparison.OrdinalIgnoreCase) ? column[columnPrefix.Length..] : column;
        // "SettingsJson" → "Settings": the storage format is not interesting to readers.
        var words = WordRegex().Matches(name).Select(m => m.Value).Where(w => w != "Json").ToList();
        if (words.Count == 0)
        {
            return column;
        }

        var builder = new StringBuilder();
        for (int i = 0; i < words.Count; i++)
        {
            string word = words[i] switch
            {
                "Url" => "URL",
                "Ip" => "IP",
                "Api" => "API",
                "ID" or "Id" => "ID",
                _ => i == 0 ? words[i] : words[i].ToLowerInvariant(),
            };
            builder.Append(i == 0 ? string.Empty : " ").Append(word);
        }

        return builder.ToString();
    }

    private static string Value(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "(empty)";
        }

        return value.Length > MAX_VALUE_LENGTH ? value[..MAX_VALUE_LENGTH] + "…" : value;
    }

    internal static string FormatDate(object? value)
    {
        var date = ValidationHelper.GetDateTime(value, DateTimeHelper.ZERO_TIME);
        return date == DateTimeHelper.ZERO_TIME ? string.Empty : date.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    }

    [GeneratedRegex("[A-Z]+(?![a-z])|[A-Z][a-z0-9]*|[a-z0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex WordRegex();
}

/// <summary>
/// Calls of one webhook (outgoing attempts or incoming calls), newest first. A row opens the call detail page (replay, skip).
/// </summary>
internal abstract class WebhookCallLogListingPage(IOptions<KenticoLabsWebhooksOptions> options) : ListingPage
{
    protected override string ObjectType => CallLogInfo.OBJECT_TYPE;

    /// <summary>
    /// Direction of the listed calls.
    /// </summary>
    protected abstract WebhookCallDirection Direction { get; }

    /// <summary>
    /// ID of the webhook (page parameter of the edit section).
    /// </summary>
    protected abstract int WebhookId { get; }

    public override Task ConfigurePage()
    {
        PageConfiguration.Caption = "Call log";
        PageConfiguration.Callouts =
        [
            new CalloutConfiguration
            {
                Content = $"Calls are kept for {options.Value.CallLogRetentionDays} days. Successful calls keep a summary; failed calls keep the redacted request and response.",
                Type = CalloutType.QuickTip,
                Placement = CalloutPlacement.OnDesk,
            },
        ];
        PageConfiguration.QueryModifiers.AddModifier((query, _) => query
            .WhereEquals(nameof(CallLogInfo.CallLogDirection), Direction.ToString())
            .WhereEquals(nameof(CallLogInfo.CallLogWebhookID), WebhookId));

        PageConfiguration.ColumnConfigurations
            .AddColumn(nameof(CallLogInfo.CallLogCreatedWhen), "When", defaultSortDirection: SortTypeEnum.Desc, minWidth: 16, maxWidth: 16,
                formatter: (value, _) => WebhookChangeHistoryListingPage.FormatDate(value))
            .AddComponentColumn(nameof(CallLogInfo.CallLogStatus), NamedComponentCellComponentNames.SIMPLE_STATUS_COMPONENT, "Status", minWidth: 13, maxWidth: 13,
                modelRetriever: (value, _) => WebhookListingCells.CallStatus(ValidationHelper.GetString(value, string.Empty)))
            .AddColumn(nameof(CallLogInfo.CallLogHttpStatusCode), "HTTP", maxWidth: 8,
                formatter: (value, _) => ValidationHelper.GetInteger(value, 0) is int code and > 0 ? code.ToString(CultureInfo.InvariantCulture) : string.Empty)
            .AddColumn(nameof(CallLogInfo.CallLogDurationMs), "Duration (ms)", maxWidth: 10)
            .AddColumn(nameof(CallLogInfo.CallLogAttemptNumber), "Attempt", maxWidth: 8)
            .AddColumn(nameof(CallLogInfo.CallLogMessageID), "Message ID", searchable: true, maxWidth: 25)
            .AddColumn(nameof(CallLogInfo.CallLogError), "Error", sortable: false, minWidth: 20,
                formatter: (value, _) => TextHelper.LimitLength(ValidationHelper.GetString(value, string.Empty), 120));

        AddDetailRowAction();

        return base.ConfigurePage();
    }

    /// <summary>
    /// Row action that opens the call detail page under this tab.
    /// </summary>
    protected abstract void AddDetailRowAction();
}
