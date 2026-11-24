using CMS.DataEngine;
using CMS.Helpers;
using CMS.Membership;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.Filters;
using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Outgoing;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Shared;

using Microsoft.Extensions.Options;

[assembly: UIPage(
    parentType: typeof(WebhooksApplicationPage),
    slug: OutgoingWebhookListingPage.SLUG,
    uiPageType: typeof(OutgoingWebhookListingPage),
    name: "Outgoing webhooks",
    templateName: TemplateNames.LISTING,
    order: WebhooksNavigationOrder.OUTGOING,
    Icon = Icons.ArrowRightRect)]

namespace Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Outgoing;

/// <summary>
/// Outgoing webhooks: name, target host, events, status (active, blocked, disabled, disabled in this environment),
/// last delivery. Webhooks enabled in another environment get an "Enable in this environment" action (D10).
/// </summary>
[UIEvaluatePermission(SystemPermissions.VIEW)]
internal sealed class OutgoingWebhookListingPage(
    IUIPermissionEvaluator permissionEvaluator,
    IOptions<KenticoLabsWebhooksOptions> options,
    IInfoProvider<OutgoingWebhookInfo> provider) : ListingPage
{
    public const string SLUG = "outgoing";

    protected override string ObjectType => OutgoingWebhookInfo.OBJECT_TYPE;

    private string Environment => options.Value.EnvironmentName ?? string.Empty;

    public override async Task ConfigurePage()
    {
        bool canCreate = (await permissionEvaluator.Evaluate(SystemPermissions.CREATE)).Succeeded;
        bool canUpdate = (await permissionEvaluator.Evaluate(SystemPermissions.UPDATE)).Succeeded;
        bool canDelete = (await permissionEvaluator.Evaluate(SystemPermissions.DELETE)).Succeeded;

        PageConfiguration.Caption = "Outgoing webhooks";
        PageConfiguration.ColumnConfigurations
            .AddColumn(nameof(OutgoingWebhookInfo.OutgoingWebhookEnabledEnvironment), visible: false)
            .AddColumn(nameof(OutgoingWebhookInfo.OutgoingWebhookEnabled), visible: false)
            .AddColumn(nameof(OutgoingWebhookInfo.OutgoingWebhookFailureCount), visible: false)
            .AddColumn(nameof(OutgoingWebhookInfo.OutgoingWebhookName), "Name", searchable: true, defaultSortDirection: SortTypeEnum.Asc, minWidth: 20)
            .AddColumn(nameof(OutgoingWebhookInfo.OutgoingWebhookTargetUrl), "Target host", searchable: true, minWidth: 15,
                formatter: (value, _) => WebhookListingCells.TargetHost(ValidationHelper.GetString(value, string.Empty)))
            .AddColumn(nameof(OutgoingWebhookInfo.OutgoingWebhookEventTypes), "Events", sortable: false, minWidth: 18,
                formatter: (value, _) => WebhookListingCells.EventTypesShort(ValidationHelper.GetString(value, string.Empty)))
            .AddComponentColumn(nameof(OutgoingWebhookInfo.OutgoingWebhookStatus), NamedComponentCellComponentNames.SIMPLE_STATUS_COMPONENT, "Status", minWidth: 13,
                modelRetriever: (value, row) => WebhookListingCells.OutgoingStatus(
                    ValidationHelper.GetString(value, string.Empty),
                    ValidationHelper.GetBoolean(row[nameof(OutgoingWebhookInfo.OutgoingWebhookEnabled)], false),
                    ValidationHelper.GetString(row[nameof(OutgoingWebhookInfo.OutgoingWebhookEnabledEnvironment)], string.Empty),
                    Environment,
                    ValidationHelper.GetInteger(row[nameof(OutgoingWebhookInfo.OutgoingWebhookFailureCount)], 0)))
            .AddColumn(nameof(OutgoingWebhookInfo.OutgoingWebhookLastDeliveryWhen), "Last delivery", minWidth: 12,
                formatter: (value, _) => WebhookChangeHistoryListingPage.FormatDate(value) is { Length: > 0 } date ? date : WebhookListingCells.NONE);

        PageConfiguration.FilterConfiguration.FormModel = new OutgoingWebhookListingFilter();
        PageConfiguration.AddEditRowAction<OutgoingWebhookEditSection>();
        PageConfiguration.TableActions.AddCommand(
            WebhookListingCells.ENABLE_HERE_LABEL,
            nameof(EnableHere),
            Icons.CheckCircle,
            actionStateEvaluator: (action, row) =>
            {
                action.Disabled = !canUpdate;
                action.Visible = WebhookListingCells.IsDisabledHere(
                    ValidationHelper.GetBoolean(row.GetValue(nameof(OutgoingWebhookInfo.OutgoingWebhookEnabled)), false),
                    ValidationHelper.GetString(row.GetValue(nameof(OutgoingWebhookInfo.OutgoingWebhookEnabledEnvironment)), string.Empty),
                    Environment);
            });
        PageConfiguration.TableActions.AddDeleteAction(nameof(Delete), actionStateEvaluator: (action, _) => action.Disabled = !canDelete);
        if (canCreate)
        {
            PageConfiguration.HeaderActions.AddLink<OutgoingWebhookCreatePage>("New outgoing webhook", Icons.Plus);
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

        info.OutgoingWebhookEnabled = true;
        info.OutgoingWebhookEnabledEnvironment = Environment;
        await provider.SetAsync(info);

        return ResponseFrom(new RowActionResult(false, true)).AddSuccessMessage($"'{info.OutgoingWebhookName}' is enabled in this environment ({Environment}).");
    }
}

/// <summary>
/// Filter of the outgoing webhook listing.
/// </summary>
internal sealed class OutgoingWebhookListingFilter
{
    [DropDownComponent(Label = "Status", Placeholder = "Any", Options = "Active;Active\r\nBlocked;Blocked", Order = 10)]
    [FilterCondition(ColumnName = nameof(OutgoingWebhookInfo.OutgoingWebhookStatus))]
    public string? Status { get; set; }

    [DropDownComponent(Label = "Enabled", Placeholder = "Any", Options = "true;Enabled\r\nfalse;Disabled", Order = 20)]
    [FilterCondition(BuilderType = typeof(BooleanWhereConditionBuilder), ColumnName = nameof(OutgoingWebhookInfo.OutgoingWebhookEnabled))]
    public string? Enabled { get; set; }
}
