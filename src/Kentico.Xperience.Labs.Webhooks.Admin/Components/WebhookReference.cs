namespace Kentico.Xperience.Labs.Webhooks.Admin.Components;

/// <summary>
/// Identifies the webhook a processor or transformer runs for.
/// </summary>
/// <param name="Id">Webhook object ID.</param>
/// <param name="Guid">Webhook object GUID.</param>
/// <param name="CodeName">Webhook code name.</param>
/// <param name="Name">Webhook display name.</param>
public sealed record WebhookReference(int Id, Guid Guid, string CodeName, string Name);
