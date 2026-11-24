namespace Kentico.Xperience.Labs.Webhooks.Admin.Data;

/// <remarks>
/// One change of a webhook definition. Properties and <see cref="TYPEINFO"/> come from the Xperience code generator
/// (<c>ChangeHistoryInfo.generated.cs</c>, see <c>scripts/Generate-WebhookClasses.ps1</c>); the object type configuration lives here.
/// </remarks>
public partial class ChangeHistoryInfo
{
    /// <summary>
    /// Class name.
    /// </summary>
    public const string CLASS_NAME = "KenticoLabsWebhooks.ChangeHistory";

    // High-volume runtime records: no CI/CD, no cache dependencies, no event log entries, no cloning.
    // Runs after the generated TYPEINFO field initializer, before the type is first used.
    static ChangeHistoryInfo()
    {
        TYPEINFO.TouchCacheDependencies = false;
        TYPEINFO.SupportsCloning = false;
        TYPEINFO.LogEvents = false;
    }
}
