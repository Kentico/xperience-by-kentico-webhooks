namespace Kentico.Xperience.Labs.Webhooks.Admin.Data;

/// <remarks>
/// An endpoint external systems call. Properties and <see cref="TYPEINFO"/> come from the Xperience code generator
/// (<c>IncomingWebhookInfo.generated.cs</c>, see <c>scripts/Generate-WebhookClasses.ps1</c>); the object type
/// configuration lives here.
/// </remarks>
public partial class IncomingWebhookInfo
{
    /// <summary>
    /// Class name.
    /// </summary>
    public const string CLASS_NAME = "KenticoLabsWebhooks.IncomingWebhook";

    // Runs after the generated TYPEINFO field initializer, before the type is first used.
    static IncomingWebhookInfo()
    {
        TYPEINFO.SensitiveColumns = [.. SecretColumns];
        TYPEINFO.ContinuousIntegrationSettings.Enabled = true;

        foreach (string column in SerializationExcludedColumns)
        {
            TYPEINFO.SerializationSettings.ExcludedFieldNames.Add(column);
        }
    }

    /// <summary>
    /// Columns holding secrets (encrypted secrets, API key hashes, their rotation data, and the hints shown instead of them). Never logged or serialized.
    /// </summary>
    public static IReadOnlyList<string> SecretColumns =>
    [
        nameof(IncomingWebhookSigningSecret),
        nameof(IncomingWebhookSigningSecretPrevious),
        nameof(IncomingWebhookSigningSecretPreviousExpiresWhen),
        nameof(IncomingWebhookApiKeyHash),
        nameof(IncomingWebhookApiKeyHashPrevious),
        nameof(IncomingWebhookApiKeyPreviousExpiresWhen),
        nameof(IncomingWebhookSigningSecretHint),
        nameof(IncomingWebhookSigningSecretCreatedWhen),
        nameof(IncomingWebhookApiKeyHint),
        nameof(IncomingWebhookApiKeyCreatedWhen),
    ];

    /// <summary>
    /// Columns the runtime updates (not administrator changes). Ignored by the change history.
    /// </summary>
    public static IReadOnlyList<string> RuntimeStateColumns =>
    [
        nameof(IncomingWebhookLastCallWhen),
        nameof(IncomingWebhookLastCallStatus),
        nameof(IncomingWebhookLastModified),
        nameof(IncomingWebhookLastModifiedByUserID),
    ];

    /// <summary>
    /// Columns left out of CI/CD files: secrets, runtime state, the enabled environment, and user IDs (environment-specific).
    /// </summary>
    internal static IReadOnlyList<string> SerializationExcludedColumns { get; } =
    [
        .. SecretColumns,
        nameof(IncomingWebhookEnabledEnvironment),
        nameof(IncomingWebhookLastCallWhen),
        nameof(IncomingWebhookLastCallStatus),
        nameof(IncomingWebhookCreatedByUserID),
        nameof(IncomingWebhookLastModifiedByUserID),
    ];
}
