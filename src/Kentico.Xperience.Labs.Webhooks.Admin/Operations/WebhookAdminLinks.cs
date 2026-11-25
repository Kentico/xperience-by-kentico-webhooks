using CMS.Base;
using CMS.EmailEngine;

using Kentico.Xperience.Labs.Webhooks.Admin.Logging;
using Kentico.Xperience.Labs.Webhooks.Admin.Outgoing.Delivery;

using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Operations;

/// <summary>
/// Absolute links into the Webhooks (Labs) application, for notification emails (no request at send time).
/// The host comes from <see cref="SystemEmailOptions.ServiceDomain"/> (the domain of links in system emails), the scheme
/// from <see cref="UrlResolveOptions.UseSSL"/>. The request host is never used: it is supplied by the client.
/// </summary>
internal sealed class WebhookAdminLinks(
    IOptionsMonitor<SystemEmailOptions> emailOptions,
    IOptionsMonitor<UrlResolveOptions> urlOptions,
    TimeProvider timeProvider,
    IWebhooksEventLogger logger)
{
    /// <summary>
    /// Path of the administration below the site root.
    /// </summary>
    public const string ADMIN_PATH = "/admin";

    /// <summary>
    /// Shortest time between two event log errors about a missing or invalid service domain.
    /// </summary>
    internal static readonly TimeSpan MissingDomainLogInterval = TimeSpan.FromHours(1);

    // Characters that end the authority of a URL, or must not appear in it: a scheme, path, query, or user info.
    private static readonly System.Buffers.SearchValues<char> notInHost = System.Buffers.SearchValues.Create("/\\?#@ \t\r\n%\"<>");

    private readonly WebhookLogThrottle<int> missingDomainLog = new(timeProvider, MissingDomainLogInterval);

    /// <summary>
    /// Administration URL without a trailing slash (for example <c>https://example.com/admin</c>), or <see langword="null"/>
    /// when the service domain is not set or is not a host name (with an optional port).
    /// </summary>
    public string? AdministrationUrl => BuildAdministrationUrl(emailOptions.CurrentValue.ServiceDomain, urlOptions.CurrentValue.UseSSL);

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
    /// Absolute URL of an administration path, or an empty string when the administration URL is unknown
    /// (an error is written to the event log, at most once per <see cref="MissingDomainLogInterval"/>).
    /// </summary>
    public string Absolute(string adminPath)
    {
        string? root = AdministrationUrl;
        if (root is null)
        {
            ReportMissingDomain();
            return string.Empty;
        }

        string relative = adminPath.StartsWith(ADMIN_PATH, StringComparison.OrdinalIgnoreCase) ? adminPath[ADMIN_PATH.Length..] : adminPath;
        return root + relative;
    }

    /// <summary>
    /// <c>{scheme}://{serviceDomain}/admin</c>, or <see langword="null"/> when <paramref name="serviceDomain"/> is empty or
    /// anything but a host with an optional port (no scheme, path, query, or user info).
    /// </summary>
    internal static string? BuildAdministrationUrl(string? serviceDomain, bool useSsl)
    {
        string domain = serviceDomain?.Trim() ?? string.Empty;
        if (domain.Length == 0 || domain.AsSpan().IndexOfAny(notInHost) >= 0)
        {
            return null;
        }

        string scheme = useSsl ? Uri.UriSchemeHttps : Uri.UriSchemeHttp;
        if (!Uri.TryCreate($"{scheme}://{domain}{ADMIN_PATH}", UriKind.Absolute, out var uri)
            || uri.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6)
            || uri.UserInfo.Length > 0
            || uri.AbsolutePath != ADMIN_PATH
            || uri.Query.Length > 0
            || uri.Fragment.Length > 0)
        {
            return null;
        }

        return uri.GetLeftPart(UriPartial.Authority) + ADMIN_PATH;
    }

    private void ReportMissingDomain()
    {
        if (!missingDomainLog.ShouldLog(0, out _))
        {
            return;
        }

        logger.LogError(
            "SERVICE_DOMAIN_MISSING",
            "Links in webhook notification emails are empty: set SystemEmailOptions.ServiceDomain to the host name (and optional port) of the administration, "
            + "for example 'example.com'. https is used unless UrlResolveOptions.UseSSL is false.");
    }
}
