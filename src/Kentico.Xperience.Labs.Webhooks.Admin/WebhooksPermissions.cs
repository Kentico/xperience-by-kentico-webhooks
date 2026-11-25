namespace Kentico.Xperience.Labs.Webhooks.Admin;

/// <summary>
/// Custom permissions of the Webhooks (Labs) application, in addition to View, Create, Update, and Delete.
/// </summary>
public static class WebhooksPermissions
{
    /// <summary>
    /// Generate, rotate, and reveal webhook secrets and credentials.
    /// </summary>
    public const string MANAGE_SECRETS = "Webhooks.ManageSecrets";

    /// <summary>
    /// Replay and skip deliveries (unblocks a blocked webhook).
    /// </summary>
    public const string REPLAY = "Webhooks.Replay";
}
