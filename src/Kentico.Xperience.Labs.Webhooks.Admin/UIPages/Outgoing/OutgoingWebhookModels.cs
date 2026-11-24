using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Outgoing;
using Kentico.Xperience.Labs.Webhooks.Admin.Security;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages.FormComponents;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Shared;

namespace Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Outgoing;

/// <summary>
/// General tab (and create page) of an outgoing webhook.
/// </summary>
[FormCategory(Label = "Delivery", Order = 70, Collapsible = true)]
internal sealed class OutgoingWebhookGeneralModel
{
    [TextInputComponent(Label = "Name", Order = 10)]
    [RequiredValidationRule]
    [MaxLengthValidationRule(200)]
    public string Name { get; set; } = string.Empty;

    [TextInputComponent(Label = "Code name", ExplanationText = "Unique. Identifies the webhook in code and CI/CD.", Order = 20)]
    [RequiredValidationRule]
    [CodeNameValidationRule]
    [MaxLengthValidationRule(100)]
    public string CodeName { get; set; } = string.Empty;

    [TextAreaComponent(Label = "Description", Order = 30)]
    public string Description { get; set; } = string.Empty;

    [TextInputComponent(Label = "Target URL", ExplanationText = "URL of the receiving system. HTTPS only; private and loopback addresses are blocked unless the application allows insecure targets.", Order = 40)]
    [RequiredValidationRule]
    [MaxLengthValidationRule(2000)]
    [WebhookTargetUrlValidationRule]
    public string TargetUrl { get; set; } = string.Empty;

    [DropDownComponent(Label = "Transformer", DataProviderType = typeof(OutgoingTransformerOptionsProvider), ExplanationText = "Builds the request from the event. Developers register transformers in code.", Order = 50)]
    [RequiredValidationRule]
    public string TransformerCodeName { get; set; } = PassthroughWebhookTransformer.CODE_NAME;

    [CheckBoxComponent(Label = "Enabled", ExplanationText = "Sends events from this environment. A webhook restored from another environment starts disabled.", Order = 60)]
    public bool Enabled { get; set; }

    [DropDownComponent(Label = "Ordering", Options = "StrictPerWebhook;One delivery at a time, in order\r\nPerSourceObject;In order per source object", Order = 80)]
    [RequiredValidationRule]
    public string OrderingMode { get; set; } = nameof(WebhookOrderingMode.StrictPerWebhook);

    [NumberInputComponent(Label = "Attempts per delivery", ExplanationText = "0 uses the configured default.", Order = 90)]
    [MinimumIntegerValueValidationRule(0)]
    [MaximumIntegerValueValidationRule(100)]
    public int MaxAttempts { get; set; }

    [NumberInputComponent(Label = "Timeout (seconds)", ExplanationText = "0 uses the configured default.", Order = 100)]
    [MinimumIntegerValueValidationRule(0)]
    [MaximumIntegerValueValidationRule(300)]
    public int TimeoutSeconds { get; set; }

    [CheckBoxComponent(Label = "Send in batches", ExplanationText = "Sends ready deliveries together when the transformer supports batching.", Order = 110)]
    public bool BatchingEnabled { get; set; } = true;
}

/// <summary>
/// Filters tab: which events the webhook receives.
/// </summary>
internal sealed class OutgoingWebhookFiltersModel
{
    [GeneralSelectorComponent(typeof(EventTypeSelectorDataProvider), Label = "Events", Placeholder = "Choose events", ExplanationText = "Events that trigger a delivery.", Order = 10)]
    public IEnumerable<string> EventTypes { get; set; } = [];

    [TextInputComponent(Label = "Custom events", ExplanationText = "Comma-separated names of events raised in code (custom.<name>), for example: order-shipped, invoice.paid", Order = 20)]
    [CustomEventNamesValidationRule]
    public string CustomEventNames { get; set; } = string.Empty;

    [GeneralSelectorComponent(typeof(ContentTypeSelectorDataProvider), Label = "Content types", Placeholder = "All content types", ExplanationText = "Content and page events only for these content types. Empty matches all.", Order = 30)]
    public IEnumerable<string> ContentTypes { get; set; } = [];

    [GeneralSelectorComponent(typeof(ChannelSelectorDataProvider), Label = "Channels", Placeholder = "All channels", ExplanationText = "Page and form events only from these channels. Empty matches all.", Order = 40)]
    public IEnumerable<string> Channels { get; set; } = [];

    [GeneralSelectorComponent(typeof(WorkspaceSelectorDataProvider), Label = "Workspaces", Placeholder = "All workspaces", ExplanationText = "Content events only from these workspaces. Empty matches all.", Order = 50)]
    public IEnumerable<string> Workspaces { get; set; } = [];

    [GeneralSelectorComponent(typeof(ObjectTypeSelectorDataProvider), Label = "Object types", Placeholder = "Choose object types", ExplanationText = "Object events for these object types. The application configuration lists the allowed types.", Order = 60)]
    public IEnumerable<string> ObjectTypes { get; set; } = [];

    [GeneralSelectorComponent(typeof(FormSelectorDataProvider), Label = "Forms", Placeholder = "All forms", ExplanationText = "Form submission events only for these forms. Empty matches all.", Order = 70)]
    public IEnumerable<string> Forms { get; set; } = [];
}

/// <summary>
/// Authentication tab: signing secret and credential sent to the target.
/// </summary>
internal sealed class OutgoingWebhookAuthenticationModel : IWebhookSecretHost
{
    public WebhookKind WebhookKind => WebhookKind.Outgoing;

    public int WebhookId { get; set; }

    [WebhookSecretComponent(SecretKind = WebhookSecretKind.SigningSecret, Label = "Signing secret", ExplanationText = "Every request is signed with Standard Webhooks headers (webhook-id, webhook-timestamp, webhook-signature). Give this secret to the receiving system.", Order = 10)]
    public string SigningSecret { get; set; } = string.Empty;

    [DropDownComponent(Label = "Target authentication", Options = "None;Signature only\r\nBearer;Bearer token (Authorization header)\r\nBasic;Basic authentication (user:password)\r\nHeader;Custom header", ExplanationText = "Credential sent with each request in addition to the signature.", Order = 20)]
    [RequiredValidationRule]
    public string TargetAuthType { get; set; } = nameof(WebhookTargetAuthType.None);

    [TextInputComponent(Label = "Header name", Order = 30)]
    [VisibleIfEqualTo(nameof(TargetAuthType), nameof(WebhookTargetAuthType.Header))]
    [MaxLengthValidationRule(100)]
    public string TargetAuthHeaderName { get; set; } = string.Empty;

    [PasswordComponent(Label = "Credential", IgnorePasswordPolicy = true, Order = 40)]
    [VisibleIfNotEqualTo(nameof(TargetAuthType), nameof(WebhookTargetAuthType.None))]
    [MaxLengthValidationRule(1000)]
    public string TargetCredential { get; set; } = string.Empty;
}

/// <summary>
/// Notifications tab.
/// </summary>
internal sealed class OutgoingWebhookNotificationsModel
{
    [GeneralSelectorComponent(typeof(UserSelectorDataProvider), Label = "Notify when blocked", Placeholder = "Choose users", ExplanationText = "Users who get an email when a delivery fails its last attempt and the webhook is blocked.", Order = 10)]
    public IEnumerable<string> NotifyUserGuids { get; set; } = [];
}
