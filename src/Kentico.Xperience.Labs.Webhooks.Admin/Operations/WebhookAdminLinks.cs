using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Operations;

/// <summary>
/// Absolute links into the Webhooks (Labs) application, for notification emails (no request at send time).
/// The administration URL comes from <see cref="KenticoLabsWebhooksOptions.AdministrationUrl"/>, or else from the last
/// administration request of the application's pages on this instance.
/// </summary>
internal sealed class WebhookAdminLinks(IOptionsMonitor<KenticoLabsWebhooksOptions> options)
{
    /// <summary>
    /// Path of the administration below the site root.
    /// </summary>
    public const string ADMIN_PATH = "/admin";

    /// <summary>
    /// Administration URL without a trailing slash (for example <c>https://example.com/admin</c>), or <see langword="null"/> when unknown.
    /// </summary>
    public string? AdministrationUrl
    {
        get =>
        options.CurrentValue.AdministrationUrl is { Length: > 0 } configured ? configured.TrimEnd('/') : field; private set;
    }

    /// <summary>
    /// Remembers the administration URL of an administration request.
    /// </summary>
    public void Remember(HttpContext? context)
    {
        if (context?.Request is { Host.HasValue: true } request)
        {
            AdministrationUrl = $"{request.Scheme}://{request.Host}{request.PathBase}{ADMIN_PATH}";
        }
    }

    /// <summary>
    /// Call log entry: <c>/admin/webhooks/call-log/{id}</c>.
    /// </summary>
    public static string CallLogPath(int callLogId) =>
        ADMIN_PATH + WebhookAdminPaths.CallLogEntry(callLogId);

    /// <summary>
    /// General tab of an outgoing webhook.
    /// </summary>
    public static string OutgoingWebhookPath(int webhookId) =>
        ADMIN_PATH + WebhookAdminPaths.OutgoingWebhook(webhookId);

    /// <summary>
    /// Absolute URL of an administration path, or the path itself when the administration URL is unknown.
    /// </summary>
    public string Absolute(string adminPath)
    {
        string? root = AdministrationUrl;
        if (root is null)
        {
            return adminPath;
        }

        string relative = adminPath.StartsWith(ADMIN_PATH, StringComparison.OrdinalIgnoreCase) ? adminPath[ADMIN_PATH.Length..] : adminPath;
        return root + relative;
    }
}
