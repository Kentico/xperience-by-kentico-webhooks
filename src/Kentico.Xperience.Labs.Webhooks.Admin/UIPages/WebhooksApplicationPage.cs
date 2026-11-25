using CMS.Membership;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.UIPages;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages;

[assembly: UIApplication(
    identifier: WebhooksApplicationPage.IDENTIFIER,
    type: typeof(WebhooksApplicationPage),
    slug: WebhooksApplicationPage.SLUG,
    name: "Webhooks (Labs)",
    category: BaseApplicationCategories.DEVELOPMENT,
    icon: Icons.IntegrationScheme,
    templateName: TemplateNames.SECTION_LAYOUT)]

namespace Kentico.Xperience.Labs.Webhooks.Admin.UIPages;

/// <summary>
/// "Webhooks (Labs)" application (Development category, global). Its side navigation lists the dashboard (landing page),
/// <see cref="Outgoing.OutgoingWebhookListingPage"/>, <see cref="Incoming.IncomingWebhookListingPage"/>, the call log, and the test console.
/// Roles need View to open it; Create, Update, Delete, and the custom <see cref="WebhooksPermissions"/> control the rest.
/// </summary>
[UIPermission(SystemPermissions.VIEW)]
[UIPermission(SystemPermissions.CREATE)]
[UIPermission(SystemPermissions.UPDATE)]
[UIPermission(SystemPermissions.DELETE)]
[UIPermission(WebhooksPermissions.MANAGE_SECRETS, "Manage secrets")]
[UIPermission(WebhooksPermissions.REPLAY, "Replay deliveries")]
internal sealed class WebhooksApplicationPage : ApplicationPage
{
    /// <summary>
    /// Application identifier.
    /// </summary>
    public const string IDENTIFIER = "Kentico.Xperience.Labs.Webhooks.Application";

    /// <summary>
    /// Application URL slug (<c>/admin/webhooks</c>).
    /// </summary>
    public const string SLUG = "webhooks";
}

/// <summary>
/// Order of the application's side navigation items; the first is the landing page.
/// </summary>
internal static class WebhooksNavigationOrder
{
    /// <summary>Dashboard (landing page).</summary>
    public const int DASHBOARD = 100;

    /// <summary>Outgoing webhooks listing.</summary>
    public const int OUTGOING = 200;

    /// <summary>Incoming webhooks listing.</summary>
    public const int INCOMING = 300;

    /// <summary>Call log of every webhook.</summary>
    public const int CALL_LOG = 400;

    /// <summary>Test console.</summary>
    public const int TEST_CONSOLE = 500;
}

/// <summary>
/// Order of the tabs (side navigation) of one webhook.
/// </summary>
internal static class WebhookTabOrder
{
    /// <summary>General.</summary>
    public const int GENERAL = 100;

    /// <summary>Filters (outgoing).</summary>
    public const int FILTERS = 200;

    /// <summary>Authentication.</summary>
    public const int AUTHENTICATION = 300;

    /// <summary>Notifications (outgoing).</summary>
    public const int NOTIFICATIONS = 400;

    /// <summary>Processor or transformer settings.</summary>
    public const int SETTINGS = 500;

    /// <summary>Call log.</summary>
    public const int CALL_LOG = 600;

    /// <summary>Change history.</summary>
    public const int CHANGE_HISTORY = 700;
}
