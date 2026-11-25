using CMS.Membership;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Labs.Webhooks.Admin.Operations;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Dashboard;

using Microsoft.AspNetCore.Http;

[assembly: UIPage(
    parentType: typeof(WebhooksApplicationPage),
    slug: WebhooksDashboardPage.SLUG,
    uiPageType: typeof(WebhooksDashboardPage),
    name: "Dashboard",
    templateName: WebhooksDashboardPage.TEMPLATE_NAME,
    order: WebhooksNavigationOrder.DASHBOARD,
    Icon = Icons.Graph)]

namespace Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Dashboard;

/// <summary>
/// Landing page of the application: calls and failures over time, calls per webhook, Blocked webhooks, pending
/// deliveries, queue and dead-letter counts, and the transport in use.
/// </summary>
[UIEvaluatePermission(SystemPermissions.VIEW)]
internal sealed class WebhooksDashboardPage(
    WebhookDashboardService dashboard,
    WebhookDeadLetterService deadLetters,
    WebhookAdminLinks links,
    IHttpContextAccessor httpContextAccessor,
    IUIPermissionEvaluator permissionEvaluator) : Page<WebhooksDashboardClientProperties>
{
    public const string SLUG = "dashboard";

    public const string TEMPLATE_NAME = "@kentico/xperience-labs-webhooks-admin/Dashboard";

    public override async Task<WebhooksDashboardClientProperties> ConfigureTemplateProperties(WebhooksDashboardClientProperties properties)
    {
        links.Remember(httpContextAccessor.HttpContext);

        properties.Data = await dashboard.GetAsync(new WebhookDashboardFilter(), CancellationToken.None);
        properties.CanReplay = (await permissionEvaluator.Evaluate(WebhooksPermissions.REPLAY)).Succeeded;
        properties.DeadLetterReplayAvailable = deadLetters.IsAvailable;

        return properties;
    }

    /// <summary>
    /// Data for another period or webhook.
    /// </summary>
    [PageCommand(CommandName = "LOAD", Permission = SystemPermissions.VIEW)]
    public async Task<ICommandResponse<WebhookDashboardData>> Load(WebhookDashboardFilter filter, CancellationToken cancellationToken) =>
        ResponseFrom(await dashboard.GetAsync(filter ?? new WebhookDashboardFilter(), cancellationToken));

    /// <summary>
    /// Queues every dead-lettered incoming call again.
    /// </summary>
    [PageCommand(CommandName = "REPLAY_DEAD_LETTERS", Permission = WebhooksPermissions.REPLAY)]
    public async Task<ICommandResponse<WebhookDashboardData>> ReplayDeadLetters(WebhookDashboardFilter filter, CancellationToken cancellationToken)
    {
        int replayed = await deadLetters.ReplayIncomingAsync(null, null, cancellationToken);
        var data = await dashboard.GetAsync(filter ?? new WebhookDashboardFilter(), cancellationToken);

        return replayed > 0
            ? ResponseFrom(data).AddSuccessMessage($"{replayed} dead-lettered incoming calls were queued again.")
            : ResponseFrom(data).AddInfoMessage("No dead-lettered incoming calls to replay.");
    }
}

/// <summary>
/// Client properties of the dashboard template.
/// </summary>
internal sealed class WebhooksDashboardClientProperties : TemplateClientProperties
{
    public WebhookDashboardData? Data { get; set; }

    /// <summary>Whether the user has <see cref="WebhooksPermissions.REPLAY"/>.</summary>
    public bool CanReplay { get; set; }

    /// <summary>Whether dead letters can be replayed (built-in transports).</summary>
    public bool DeadLetterReplayAvailable { get; set; }

}
