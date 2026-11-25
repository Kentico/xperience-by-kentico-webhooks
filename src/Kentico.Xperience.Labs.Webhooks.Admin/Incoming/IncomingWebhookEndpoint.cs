namespace Kentico.Xperience.Labs.Webhooks.Admin.Incoming;

/// <summary>
/// URL of the endpoint external systems call for an incoming webhook: <c>POST {site}/webhooks/in/{webhookGuid}</c>.
/// </summary>
public static class IncomingWebhookEndpoint
{
    /// <summary>
    /// Route prefix of incoming webhook endpoints.
    /// </summary>
    public const string PATH_PREFIX = "/webhooks/in/";

    /// <summary>
    /// Route template (ASP.NET Core) of the endpoint.
    /// </summary>
    public const string ROUTE_TEMPLATE = "webhooks/in/{webhookGuid:guid}";

    /// <summary>
    /// Path of the endpoint for a webhook, for example <c>/webhooks/in/3f2c…</c>.
    /// </summary>
    public static string GetPath(Guid webhookGuid) => PATH_PREFIX + webhookGuid.ToString("D");

    /// <summary>
    /// Absolute endpoint URL on <paramref name="siteBaseUrl"/> (scheme, host, and optional path base).
    /// </summary>
    public static string GetUrl(string siteBaseUrl, Guid webhookGuid)
    {
        ArgumentNullException.ThrowIfNull(siteBaseUrl);

        return siteBaseUrl.TrimEnd('/') + GetPath(webhookGuid);
    }
}
