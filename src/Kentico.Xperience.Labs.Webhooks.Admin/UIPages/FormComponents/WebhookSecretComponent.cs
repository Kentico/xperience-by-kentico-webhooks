using System.Globalization;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Admin.Base.Forms;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Security;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages.FormComponents;

[assembly: RegisterFormComponent(WebhookSecretComponent.IDENTIFIER, typeof(WebhookSecretComponent), "Webhook secret")]

namespace Kentico.Xperience.Labs.Webhooks.Admin.UIPages.FormComponents;

/// <summary>
/// Model of a page that hosts <see cref="WebhookSecretComponent"/>: tells the component which webhook it manages.
/// </summary>
internal interface IWebhookSecretHost
{
    public WebhookKind WebhookKind { get; }

    public int WebhookId { get; }
}

/// <summary>
/// Shows the state of a webhook secret, generates or rotates it, and ends a rotation window early. The new value is
/// returned once by the <see cref="WebhookSecretComponent.Generate"/> command and never stored in plain text.
/// </summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false)]
internal sealed class WebhookSecretComponentAttribute : FormComponentAttribute
{
    public WebhookSecretKind SecretKind { get; set; }
}

internal sealed class WebhookSecretComponentProperties : FormComponentProperties
{
    public WebhookSecretKind SecretKind { get; set; }
}

internal sealed class WebhookSecretClientProperties : FormComponentClientProperties<string>
{
    /// <summary>Secret name in sentences, for example "signing secret".</summary>
    public string SecretName { get; set; } = string.Empty;

    public bool IsSet { get; set; }

    public string Hint { get; set; } = string.Empty;

    public string? CreatedWhen { get; set; }

    public string? PreviousExpiresWhen { get; set; }

    /// <summary>Whether this environment can decrypt the stored secret (D10: restored from another environment).</summary>
    public bool CanDecrypt { get; set; } = true;

    /// <summary>Whether the user has <see cref="WebhooksPermissions.MANAGE_SECRETS"/>.</summary>
    public bool CanManage { get; set; }
}

/// <summary>
/// Result of the <see cref="WebhookSecretComponent.Generate"/> and <see cref="WebhookSecretComponent.RevokePrevious"/> commands.
/// </summary>
internal sealed record WebhookSecretGenerateResult(bool Success, string? Secret, bool IsSet, string Hint, string? CreatedWhen, string? PreviousExpiresWhen, bool CanDecrypt = true);

[ComponentAttribute(typeof(WebhookSecretComponentAttribute))]
internal sealed class WebhookSecretComponent(WebhookSecretManager secretManager, IUIPermissionEvaluator permissionEvaluator)
    : FormComponent<WebhookSecretComponentProperties, WebhookSecretClientProperties, string>
{
    public const string IDENTIFIER = "Kentico.Xperience.Labs.Webhooks.Secret";

    public override string ClientComponentName => "@kentico/xperience-labs-webhooks-admin/WebhookSecret";

    /// <summary>
    /// Generates a new secret (or rotates the current one) and returns it once. Requires <see cref="WebhooksPermissions.MANAGE_SECRETS"/>.
    /// </summary>
    [FormComponentCommand]
    public async Task<ICommandResponse<WebhookSecretGenerateResult>> Generate()
    {
        var (host, error) = await Authorize();
        if (host is null)
        {
            return ResponseFrom(Failed()).AddErrorMessage(error!);
        }

        var generated = secretManager.Generate(host.WebhookKind, host.WebhookId, Properties.SecretKind);
        if (generated is null)
        {
            return ResponseFrom(Failed()).AddErrorMessage("The webhook no longer exists.");
        }

        var state = generated.State;
        return ResponseFrom(new WebhookSecretGenerateResult(true, generated.Value, state.IsSet, state.Hint, Format(state.CreatedWhen), Format(state.PreviousExpiresWhen)))
            .AddSuccessMessage($"New {SecretName()} generated. Copy it now: it is not shown again.");
    }

    /// <summary>
    /// Ends the rotation window: the previous value stops working now. Requires <see cref="WebhooksPermissions.MANAGE_SECRETS"/>.
    /// </summary>
    [FormComponentCommand]
    public async Task<ICommandResponse<WebhookSecretGenerateResult>> RevokePrevious()
    {
        var (host, error) = await Authorize();
        if (host is null)
        {
            return ResponseFrom(Failed()).AddErrorMessage(error!);
        }

        var state = secretManager.RevokePrevious(host.WebhookKind, host.WebhookId, Properties.SecretKind);
        if (state is null)
        {
            return ResponseFrom(Failed()).AddErrorMessage("The webhook no longer exists.");
        }

        return ResponseFrom(new WebhookSecretGenerateResult(true, null, state.IsSet, state.Hint, Format(state.CreatedWhen), Format(state.PreviousExpiresWhen), state.CanDecrypt))
            .AddSuccessMessage($"The previous {SecretName()} no longer works.");
    }

    protected override async Task ConfigureClientProperties(WebhookSecretClientProperties clientProperties)
    {
        clientProperties.SecretName = SecretName();
        clientProperties.CanManage = (await permissionEvaluator.Evaluate(WebhooksPermissions.MANAGE_SECRETS)).Succeeded;

        var host = GetHost();
        var state = host is null || host.WebhookId <= 0 ? null : secretManager.GetState(host.WebhookKind, host.WebhookId, Properties.SecretKind);
        if (state is not null)
        {
            clientProperties.IsSet = state.IsSet;
            clientProperties.Hint = state.Hint;
            clientProperties.CreatedWhen = Format(state.CreatedWhen);
            clientProperties.PreviousExpiresWhen = Format(state.PreviousExpiresWhen);
            clientProperties.CanDecrypt = state.CanDecrypt;
        }

        // The value never carries the secret.
        clientProperties.Value = string.Empty;

        await base.ConfigureClientProperties(clientProperties);
    }

    public override string GetValue() => string.Empty;

    private async Task<(IWebhookSecretHost? Host, string? Error)> Authorize()
    {
        var host = GetHost();
        if (host is null || host.WebhookId <= 0)
        {
            return (null, "Save the webhook before generating a secret.");
        }

        if (!(await permissionEvaluator.Evaluate(WebhooksPermissions.MANAGE_SECRETS)).Succeeded)
        {
            return (null, "You need the 'Manage secrets' permission of the Webhooks (Labs) application.");
        }

        return (host, null);
    }

    private IWebhookSecretHost? GetHost() =>
        FormContext?.GetType().GetProperty("EditedModel")?.GetValue(FormContext) as IWebhookSecretHost;

    private string SecretName() => Properties.SecretKind == WebhookSecretKind.ApiKey ? "API key" : "signing secret";

    private static WebhookSecretGenerateResult Failed() => new(false, null, false, string.Empty, null, null);

    private static string? Format(DateTime? value) =>
        value?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
}
