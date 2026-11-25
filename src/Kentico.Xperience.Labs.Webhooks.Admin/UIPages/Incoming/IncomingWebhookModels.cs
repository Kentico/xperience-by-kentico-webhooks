using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Incoming;
using Kentico.Xperience.Labs.Webhooks.Admin.Security;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages.FormComponents;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Shared;

namespace Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Incoming;

/// <summary>
/// Create page of an incoming webhook, and the base of the General tab.
/// </summary>
[FormCategory(Label = "Limits", Order = 70, Collapsible = true)]
internal class IncomingWebhookGeneralModel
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

    [DropDownComponent(Label = "Processor", DataProviderType = typeof(IncomingProcessorOptionsProvider), ExplanationText = "Handles the received payload. Developers register processors in code.", Order = 40)]
    [RequiredValidationRule]
    public string ProcessorCodeName { get; set; } = LogWebhookProcessor.CODE_NAME;

    [DropDownComponent(Label = "Processing", Options = "Queued;Queued (respond 202, process in the background)\r\nInline;Inline (process during the request)", Order = 50)]
    [RequiredValidationRule]
    public string ProcessingMode { get; set; } = nameof(WebhookProcessingMode.Queued);

    [CheckBoxComponent(Label = "Enabled", ExplanationText = "Accepts calls in this environment. A webhook restored from another environment starts disabled.", Order = 60)]
    public bool Enabled { get; set; }

    [NumberInputComponent(Label = "Requests per minute", ExplanationText = "0 uses the configured default.", Order = 80)]
    [MinimumIntegerValueValidationRule(0)]
    [MaximumIntegerValueValidationRule(1_000_000)]
    public int RateLimitPerMinute { get; set; }

    [NumberInputComponent(Label = "Largest payload (bytes)", ExplanationText = "0 uses the configured default.", Order = 90)]
    [MinimumIntegerValueValidationRule(0)]
    [MaximumIntegerValueValidationRule(100 * 1024 * 1024)]
    public int MaxPayloadBytes { get; set; }
}

/// <summary>
/// General tab: the create fields plus the endpoint URL.
/// </summary>
internal sealed class IncomingWebhookEditGeneralModel : IncomingWebhookGeneralModel
{
    [CopyableTextComponent(Label = "Endpoint URL", ExplanationText = "The external system sends POST requests to this URL.", Order = 5)]
    public string EndpointUrl { get; set; } = string.Empty;
}

/// <summary>
/// Authentication tab: how callers authenticate.
/// </summary>
internal sealed class IncomingWebhookAuthenticationModel : IWebhookSecretHost
{
    public WebhookKind WebhookKind => WebhookKind.Incoming;

    public int WebhookId { get; set; }

    [DropDownComponent(Label = "Authentication", Options = "StandardWebhooks;Standard Webhooks signature\r\nApiKey;API key header", ExplanationText = "Standard Webhooks verifies the webhook-signature header and a 5-minute timestamp window.", Order = 10)]
    [RequiredValidationRule]
    public string AuthType { get; set; } = nameof(WebhookAuthType.StandardWebhooks);

    [WebhookSecretComponent(SecretKind = WebhookSecretKind.SigningSecret, Label = "Signing secret", ExplanationText = "Give this secret to the sending system. It signs each request with it.", Order = 20)]
    [VisibleIfEqualTo(nameof(AuthType), nameof(WebhookAuthType.StandardWebhooks))]
    public string SigningSecret { get; set; } = string.Empty;

    [WebhookSecretComponent(SecretKind = WebhookSecretKind.ApiKey, Label = "API key", ExplanationText = "Give this key to the sending system. Only its hash is stored.", Order = 30)]
    [VisibleIfEqualTo(nameof(AuthType), nameof(WebhookAuthType.ApiKey))]
    public string ApiKey { get; set; } = string.Empty;

    [TextInputComponent(Label = "API key header", ExplanationText = "Header that carries the key. Empty uses X-Api-Key.", Order = 40)]
    [VisibleIfEqualTo(nameof(AuthType), nameof(WebhookAuthType.ApiKey))]
    [MaxLengthValidationRule(100)]
    public string ApiKeyHeaderName { get; set; } = string.Empty;

    [TextAreaComponent(Label = "IP allowlist", ExplanationText = "IP addresses or CIDR ranges, one per line. Empty allows all addresses.", Order = 50)]
    [IpAllowlistValidationRule]
    public string IpAllowlist { get; set; } = string.Empty;
}
