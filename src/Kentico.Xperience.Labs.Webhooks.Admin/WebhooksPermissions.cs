namespace Kentico.Xperience.Labs.Webhooks.Admin;

/// <summary>
/// Custom permissions of the Webhooks (Labs) application, in addition to View, Create, Update, and Delete.
/// Update also covers secrets (generate, rotate, revoke, set the target credential, sign test console previews with the stored secret).
/// </summary>
public static class WebhooksPermissions
{
    /// <summary>
    /// Replay and skip deliveries (unblocks a blocked webhook).
    /// </summary>
    public const string REPLAY = "Webhooks.Replay";
}
