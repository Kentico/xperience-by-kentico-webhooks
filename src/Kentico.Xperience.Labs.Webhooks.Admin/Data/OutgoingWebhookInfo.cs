namespace Kentico.Xperience.Labs.Webhooks.Admin.Data;

/// <remarks>
/// A subscription that sends Xperience events to an external URL. Properties and <see cref="TYPEINFO"/> come from the
/// Xperience code generator (<c>OutgoingWebhookInfo.generated.cs</c>, see <c>scripts/Generate-WebhookClasses.ps1</c>);
/// the object type configuration lives here.
/// </remarks>
public partial class OutgoingWebhookInfo
{
    /// <summary>
    /// Class name.
    /// </summary>
    public const string CLASS_NAME = "KenticoLabsWebhooks.OutgoingWebhook";

    // Runs after the generated TYPEINFO field initializer, before the type is first used.
    static OutgoingWebhookInfo()
    {
        TYPEINFO.SensitiveColumns = [.. SecretColumns];
        TYPEINFO.ContinuousIntegrationSettings.Enabled = true;

        foreach (string column in SerializationExcludedColumns)
        {
            TYPEINFO.SerializationSettings.ExcludedFieldNames.Add(column);
        }
    }

    /// <summary>
    /// Columns holding secrets (encrypted signing secrets, target credential, rotation data, and the hints shown instead of them). Never logged or serialized.
    /// </summary>
    public static IReadOnlyList<string> SecretColumns =>
    [
        nameof(OutgoingWebhookSigningSecret),
        nameof(OutgoingWebhookSigningSecretPrevious),
        nameof(OutgoingWebhookSigningSecretPreviousExpiresWhen),
        nameof(OutgoingWebhookTargetCredential),
        nameof(OutgoingWebhookSigningSecretHint),
        nameof(OutgoingWebhookSigningSecretCreatedWhen),
        nameof(OutgoingWebhookTargetCredentialSetWhen),
    ];

    /// <summary>
    /// Columns the runtime updates (not administrator changes). Ignored by the change history.
    /// </summary>
    public static IReadOnlyList<string> RuntimeStateColumns =>
    [
        nameof(OutgoingWebhookStatus),
        nameof(OutgoingWebhookBlockedDeliveryID),
        nameof(OutgoingWebhookNextSequenceNumber),
        nameof(OutgoingWebhookFailureCount),
        nameof(OutgoingWebhookLastDeliveryWhen),
        nameof(OutgoingWebhookLastDeliveryStatus),
        nameof(OutgoingWebhookLastModified),
        nameof(OutgoingWebhookLastModifiedByUserID),
    ];

    /// <summary>
    /// Columns left out of CI/CD files: secrets, runtime state, the enabled environment, and user IDs (environment-specific).
    /// </summary>
    internal static IReadOnlyList<string> SerializationExcludedColumns { get; } =
    [
        .. SecretColumns,
        nameof(OutgoingWebhookEnabledEnvironment),
        nameof(OutgoingWebhookStatus),
        nameof(OutgoingWebhookBlockedDeliveryID),
        nameof(OutgoingWebhookNextSequenceNumber),
        nameof(OutgoingWebhookFailureCount),
        nameof(OutgoingWebhookLastDeliveryWhen),
        nameof(OutgoingWebhookLastDeliveryStatus),
        nameof(OutgoingWebhookCreatedByUserID),
        nameof(OutgoingWebhookLastModifiedByUserID),
    ];
}
