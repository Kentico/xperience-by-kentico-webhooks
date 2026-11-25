using Kentico.Xperience.Labs.Webhooks.Admin.Data;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Security;

/// <summary>
/// Where a protected value is stored: object type, object GUID, and column. <see cref="IWebhookSecretProtector"/> binds the
/// ciphertext to it (AES-GCM associated data), so a value copied to another row or column does not decrypt.
/// </summary>
/// <param name="ObjectType">Object type of the row, for example <see cref="OutgoingWebhookInfo.OBJECT_TYPE"/>.</param>
/// <param name="ObjectGuid">GUID of the row.</param>
/// <param name="ColumnName">Column that holds the value.</param>
public readonly record struct WebhookSecretContext(string ObjectType, Guid ObjectGuid, string ColumnName)
{
    /// <summary>
    /// Context of a column of an outgoing webhook.
    /// </summary>
    public static WebhookSecretContext For(OutgoingWebhookInfo info, string columnName)
    {
        ArgumentNullException.ThrowIfNull(info);

        return new(OutgoingWebhookInfo.OBJECT_TYPE, info.OutgoingWebhookGUID, columnName);
    }

    /// <summary>
    /// Context of a column of an incoming webhook.
    /// </summary>
    public static WebhookSecretContext For(IncomingWebhookInfo info, string columnName)
    {
        ArgumentNullException.ThrowIfNull(info);

        return new(IncomingWebhookInfo.OBJECT_TYPE, info.IncomingWebhookGUID, columnName);
    }

    /// <summary>
    /// Whether every part is set (a value can't be bound to an empty GUID: the row gets its GUID when saved).
    /// </summary>
    public bool IsComplete =>
        !string.IsNullOrEmpty(ObjectType) && ObjectGuid != Guid.Empty && !string.IsNullOrEmpty(ColumnName);
}
