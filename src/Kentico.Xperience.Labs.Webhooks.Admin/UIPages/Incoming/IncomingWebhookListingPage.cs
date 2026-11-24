using CMS.DataEngine;
using CMS.Helpers;
using CMS.Membership;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.Filters;
using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Incoming;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Shared;

using Microsoft.Extensions.Options;

[assembly: UIPage(
    parentType: typeof(WebhooksApplicationPage),
    slug: IncomingWebhookListingPage.SLUG,
    uiPageType: typeof(IncomingWebhookListingPage),
    name: "Incoming webhooks",
    templateName: TemplateNames.LISTING,
    order: WebhooksNavigationOrder.INCOMING,
    Icon = Icons.ArrowLeftRect)]

namespace Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Incoming;

/// <summary>
/// Incoming webhooks: name, processor, authentication, status (enabled, disabled, disabled in this environment), last call,
/// last status. Webhooks enabled in another environment get an "Enable in this environment" action (D10).
/// </summary>
[UIEvaluatePermission(SystemPermissions.VIEW)]
internal sealed class IncomingWebhookListingPage(
    IUIPermissionEvaluator permissionEvaluator,
    IOptions<KenticoLabsWebhooksOptions> options,
    IInfoProvider<IncomingWebhookInfo> provider) : ListingPage
{
    public const string SLUG = "incoming";

    protected override string ObjectType => IncomingWebhookInfo.OBJECT_TYPE;

    private string Environment => options.Value.EnvironmentName ?? string.Empty;

    public override async Task ConfigurePage()
    {
        bool canCreate = (await permissionEvaluator.Evaluate(SystemPermissions.CREATE)).Succeeded;
        bool canUpdate = (await permissionEvaluator.Evaluate(SystemPermissions.UPDATE)).Succeeded;
        bool canDelete = (await permissionEvaluator.Evaluate(SystemPermissions.DELETE)).Succeeded;

        PageConfiguration.Caption = "Incoming webhooks";
        PageConfiguration.ColumnConfigurations
            .AddColumn(nameof(IncomingWebhookInfo.IncomingWebhookEnabledEnvironment), visible: false)
            .AddColumn(nameof(IncomingWebhookInfo.IncomingWebhookName), "Name", searchable: true, defaultSortDirection: SortTypeEnum.Asc, minWidth: 16)
            .AddColumn(nameof(IncomingWebhookInfo.IncomingWebhookProcessorCodeName), "Processor", searchable: true, minWidth: 12)
            .AddColumn(nameof(IncomingWebhookInfo.IncomingWebhookAuthType), "Authentication", minWidth: 11,
                formatter: (value, _) => ValidationHelper.GetString(value, string.Empty) == nameof(WebhookAuthType.ApiKey) ? "API key" : "Signature")
            .AddComponentColumn(nameof(IncomingWebhookInfo.IncomingWebhookEnabled), NamedComponentCellComponentNames.SIMPLE_STATUS_COMPONENT, "Status", minWidth: 11,
                modelRetriever: (value, row) => WebhookListingCells.IncomingStatus(
                    ValidationHelper.GetBoolean(value, false),
                    ValidationHelper.GetString(row[nameof(IncomingWebhookInfo.IncomingWebhookEnabledEnvironment)], string.Empty),
                    Environment))
            .AddColumn(nameof(IncomingWebhookInfo.IncomingWebhookLastCallWhen), "Last call", minWidth: 11,
                formatter: (value, _) => WebhookChangeHistoryListingPage.FormatDate(value) is { Length: > 0 } date ? date : WebhookListingCells.NONE)
            .AddComponentColumn(nameof(IncomingWebhookInfo.IncomingWebhookLastCallStatus), NamedComponentCellComponentNames.SIMPLE_STATUS_COMPONENT, "Last status", minWidth: 11,
                modelRetriever: (value, _) => WebhookListingCells.CallStatus(ValidationHelper.GetString(value, string.Empty)));

        PageConfiguration.FilterConfiguration.FormModel = new IncomingWebhookListingFilter();
        PageConfiguration.AddEditRowAction<IncomingWebhookEditSection>();
        PageConfiguration.TableActions.AddCommand(
            WebhookListingCells.ENABLE_HERE_LABEL,
            nameof(EnableHere),
            Icons.CheckCircle,
            actionStateEvaluator: (action, row) =>
            {
                action.Disabled = !canUpdate;
                action.Visible = WebhookListingCells.IsDisabledHere(
                    ValidationHelper.GetBoolean(row.GetValue(nameof(IncomingWebhookInfo.IncomingWebhookEnabled)), false),
                    ValidationHelper.GetString(row.GetValue(nameof(IncomingWebhookInfo.IncomingWebhookEnabledEnvironment)), string.Empty),
                    Environment);
            });
        PageConfiguration.TableActions.AddDeleteAction(nameof(Delete), actionStateEvaluator: (action, _) => action.Disabled = !canDelete);
        if (canCreate)
        {
            PageConfiguration.HeaderActions.AddLink<IncomingWebhookCreatePage>("New incoming webhook", Icons.Plus);
        }

        await base.ConfigurePage();
    }

    [PageCommand(Permission = SystemPermissions.DELETE)]
    public override Task<ICommandResponse<RowActionResult>> Delete(int id) => base.Delete(id);

    /// <summary>
    /// Enables a webhook that was enabled in another environment (restored through CI/CD or a database copy) here.
    /// </summary>
    [PageCommand(Permission = SystemPermissions.UPDATE)]
    public async Task<ICommandResponse<RowActionResult>> EnableHere(int id)
    {
        var info = await provider.GetAsync(id);
        if (info is null)
        {
            return ResponseFrom(new RowActionResult(false, true)).AddErrorMessage("The webhook no longer exists.");
        }

        info.IncomingWebhookEnabled = true;
        info.IncomingWebhookEnabledEnvironment = Environment;
        await provider.SetAsync(info);

        return ResponseFrom(new RowActionResult(false, true)).AddSuccessMessage($"'{info.IncomingWebhookName}' is enabled in this environment ({Environment}).");
    }
}

/// <summary>
/// Filter of the incoming webhook listing.
/// </summary>
internal sealed class IncomingWebhookListingFilter
{
    [DropDownComponent(Label = "Last status", Placeholder = "Any", Options = "Succeeded;Succeeded\r\nFailed;Failed\r\nRejected;Rejected\r\nDuplicate;Duplicate\r\nRateLimited;Rate limited", Order = 10)]
    [FilterCondition(ColumnName = nameof(IncomingWebhookInfo.IncomingWebhookLastCallStatus))]
    public string? LastCallStatus { get; set; }

    [DropDownComponent(Label = "Enabled", Placeholder = "Any", Options = "true;Enabled\r\nfalse;Disabled", Order = 20)]
    [FilterCondition(BuilderType = typeof(BooleanWhereConditionBuilder), ColumnName = nameof(IncomingWebhookInfo.IncomingWebhookEnabled))]
    public string? Enabled { get; set; }
}
