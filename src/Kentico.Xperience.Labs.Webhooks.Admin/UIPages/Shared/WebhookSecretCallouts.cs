using Kentico.Xperience.Admin.Base;

namespace Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Shared;

/// <summary>
/// Callouts about stored secrets.
/// </summary>
internal static class WebhookSecretCallouts
{
    /// <summary>
    /// The stored secret can't be decrypted with this environment's key (database restored from another environment, or
    /// the encryption key changed): requests can't be signed or verified until a new secret is generated.
    /// </summary>
    public static CalloutConfiguration CannotDecrypt(string secretName) => new()
    {
        Headline = $"Regenerate the {secretName}",
        Content = $"The {secretName} can't be decrypted in this environment (the database comes from another environment, or the encryption key changed). Generate a new one on the Authentication tab and give it to the other system.",
        Type = CalloutType.FriendlyWarning,
        Placement = CalloutPlacement.OnDesk,
    };
}
