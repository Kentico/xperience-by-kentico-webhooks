using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Admin.Base.Forms;
using Kentico.Xperience.Labs.Webhooks.Admin.Outgoing;
using Kentico.Xperience.Labs.Webhooks.Admin.Security;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Shared;

[assembly: RegisterFormValidationRule(WebhookTargetUrlValidationRule.IDENTIFIER, typeof(WebhookTargetUrlValidationRule), "Webhook target URL", "Checks an outgoing webhook target URL against the outbound URL rules.")]
[assembly: RegisterFormValidationRule(IpAllowlistValidationRule.IDENTIFIER, typeof(IpAllowlistValidationRule), "IP allowlist", "Checks that every line is an IP address or CIDR range.")]
[assembly: RegisterFormValidationRule(CustomEventNamesValidationRule.IDENTIFIER, typeof(CustomEventNamesValidationRule), "Custom webhook event names", "Checks custom event names.")]

namespace Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Shared;

/// <summary>
/// Validates the field with <see cref="IWebhookTargetUrlValidator"/> (absolute URL, HTTPS, no private or loopback targets, host allowlist).
/// </summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false)]
internal sealed class WebhookTargetUrlValidationRuleAttribute : ValidationRuleAttribute
{
}

[ValidationRuleAttribute(typeof(WebhookTargetUrlValidationRuleAttribute))]
internal sealed class WebhookTargetUrlValidationRule(IWebhookTargetUrlValidator validator) : ValidationRule<string>
{
    public const string IDENTIFIER = "Kentico.Xperience.Labs.Webhooks.TargetUrl";

    public override async Task<ValidationResult> Validate(string value, IFormFieldValueProvider formFieldValueProvider)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return await ValidationResult.SuccessResult();
        }

        var result = await validator.ValidateAsync(value.Trim());
        return result.IsValid
            ? await ValidationResult.SuccessResult()
            : await ValidationResult.FailResult(result.Error ?? "The target URL is not allowed.");
    }
}

/// <summary>
/// Validates an IP allowlist (<see cref="IpAllowlist"/>).
/// </summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false)]
internal sealed class IpAllowlistValidationRuleAttribute : ValidationRuleAttribute
{
}

[ValidationRuleAttribute(typeof(IpAllowlistValidationRuleAttribute))]
internal sealed class IpAllowlistValidationRule : ValidationRule<string>
{
    public const string IDENTIFIER = "Kentico.Xperience.Labs.Webhooks.IpAllowlist";

    public override Task<ValidationResult> Validate(string value, IFormFieldValueProvider formFieldValueProvider) =>
        IpAllowlist.TryParse(value, out _, out string? error)
            ? ValidationResult.SuccessResult()
            : ValidationResult.FailResult(error);
}

/// <summary>
/// Validates a list of custom event names (<see cref="WebhookEventTypes.ParseCustomNames"/>).
/// </summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false)]
internal sealed class CustomEventNamesValidationRuleAttribute : ValidationRuleAttribute
{
}

[ValidationRuleAttribute(typeof(CustomEventNamesValidationRuleAttribute))]
internal sealed class CustomEventNamesValidationRule : ValidationRule<string>
{
    public const string IDENTIFIER = "Kentico.Xperience.Labs.Webhooks.CustomEventNames";

    public override Task<ValidationResult> Validate(string value, IFormFieldValueProvider formFieldValueProvider)
    {
        string? invalid = WebhookEventTypes.ParseCustomNames(value).FirstOrDefault(n => !WebhookEventTypes.IsValidCustomName(n));

        return invalid is null
            ? ValidationResult.SuccessResult()
            : ValidationResult.FailResult($"'{invalid}' is not a valid event name. Use lowercase letters, digits, '.', '-', or '_'.");
    }
}
