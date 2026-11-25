using CMS.DataEngine;
using CMS.Helpers;
using CMS.Membership;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.Forms;
using Kentico.Xperience.Admin.Base.Forms.Internal;
using Kentico.Xperience.Labs.Webhooks.Admin.Components;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Outgoing;
using Kentico.Xperience.Labs.Webhooks.Admin.Security;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Outgoing;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Shared;

using Microsoft.Extensions.Options;

[assembly: UIPage(typeof(OutgoingWebhookListingPage), "create", typeof(OutgoingWebhookCreatePage), "New outgoing webhook", TemplateNames.EDIT, UIPageOrder.NoOrder)]
[assembly: UIPage(typeof(OutgoingWebhookListingPage), PageParameterConstants.PARAMETERIZED_SLUG, typeof(OutgoingWebhookEditSection), "Edit", TemplateNames.SECTION_LAYOUT, UIPageOrder.NoOrder)]
[assembly: UIPage(typeof(OutgoingWebhookEditSection), "general", typeof(OutgoingWebhookGeneralPage), "General", TemplateNames.EDIT, WebhookTabOrder.GENERAL)]
[assembly: UIPage(typeof(OutgoingWebhookEditSection), "filters", typeof(OutgoingWebhookFiltersPage), "Filters", TemplateNames.EDIT, WebhookTabOrder.FILTERS)]
[assembly: UIPage(typeof(OutgoingWebhookEditSection), "authentication", typeof(OutgoingWebhookAuthenticationPage), "Authentication", TemplateNames.EDIT, WebhookTabOrder.AUTHENTICATION)]
[assembly: UIPage(typeof(OutgoingWebhookEditSection), "notifications", typeof(OutgoingWebhookNotificationsPage), "Notifications", TemplateNames.EDIT, WebhookTabOrder.NOTIFICATIONS)]
[assembly: UIPage(typeof(OutgoingWebhookEditSection), "settings", typeof(OutgoingWebhookSettingsPage), "Settings", TemplateNames.EDIT, WebhookTabOrder.SETTINGS)]
[assembly: UIPage(typeof(OutgoingWebhookEditSection), "call-log", typeof(OutgoingWebhookCallLogPage), "Call log", TemplateNames.LISTING, WebhookTabOrder.CALL_LOG)]
[assembly: UIPage(typeof(OutgoingWebhookEditSection), "change-history", typeof(OutgoingWebhookChangeHistoryPage), "Change history", TemplateNames.LISTING, WebhookTabOrder.CHANGE_HISTORY)]

namespace Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Outgoing;

/// <summary>
/// Maps the General model to and from <see cref="OutgoingWebhookInfo"/> (create page and General tab).
/// </summary>
internal static class OutgoingWebhookGeneral
{
    public static OutgoingWebhookGeneralModel ToModel(OutgoingWebhookInfo info, string environment) => new()
    {
        Name = info.OutgoingWebhookName,
        CodeName = info.OutgoingWebhookCodeName,
        Description = info.OutgoingWebhookDescription,
        TargetUrl = info.OutgoingWebhookTargetUrl,
        TransformerCodeName = info.OutgoingWebhookTransformerCodeName,
        Enabled = WebhookListingCells.IsEnabledHere(info.OutgoingWebhookEnabled, info.OutgoingWebhookEnabledEnvironment, environment),
        OrderingMode = string.IsNullOrEmpty(info.OutgoingWebhookOrderingMode) ? nameof(WebhookOrderingMode.StrictPerWebhook) : info.OutgoingWebhookOrderingMode,
        MaxAttempts = info.OutgoingWebhookMaxAttempts,
        TimeoutSeconds = info.OutgoingWebhookTimeoutSeconds,
        BatchingEnabled = info.OutgoingWebhookBatchingEnabled,
    };

    /// <summary>
    /// Applies the model; returns an error message or <see langword="null"/>.
    /// </summary>
    public static string? Apply(OutgoingWebhookGeneralModel model, OutgoingWebhookInfo info, IInfoProvider<OutgoingWebhookInfo> provider, IWebhookComponentRegistry registry, string environment)
    {
        string codeName = model.CodeName.Trim();
        bool duplicate = provider.Get()
            .WhereEquals(nameof(OutgoingWebhookInfo.OutgoingWebhookCodeName), codeName)
            .WhereNotEquals(nameof(OutgoingWebhookInfo.OutgoingWebhookID), info.OutgoingWebhookID)
            .Count > 0;
        if (duplicate)
        {
            return $"An outgoing webhook with code name '{codeName}' already exists.";
        }

        if (registry.FindOutgoingTransformer(model.TransformerCodeName) is null)
        {
            return $"The transformer '{model.TransformerCodeName}' is not registered.";
        }

        if (!Enum.TryParse<WebhookOrderingMode>(model.OrderingMode, out var ordering))
        {
            return "Choose an ordering mode.";
        }

        info.OutgoingWebhookName = model.Name.Trim();
        info.OutgoingWebhookCodeName = codeName;
        info.OutgoingWebhookDescription = model.Description ?? string.Empty;
        info.OutgoingWebhookTargetUrl = model.TargetUrl.Trim();
        info.OutgoingWebhookTransformerCodeName = model.TransformerCodeName;
        info.OutgoingWebhookOrderingMode = ordering.ToString();
        info.OutgoingWebhookMaxAttempts = model.MaxAttempts;
        info.OutgoingWebhookTimeoutSeconds = model.TimeoutSeconds;
        info.OutgoingWebhookBatchingEnabled = model.BatchingEnabled;
        ApplyEnabled(model.Enabled, info, environment);

        return null;
    }

    private static void ApplyEnabled(bool enabled, OutgoingWebhookInfo info, string environment)
    {
        bool enabledHere = WebhookListingCells.IsEnabledHere(info.OutgoingWebhookEnabled, info.OutgoingWebhookEnabledEnvironment, environment);
        if (enabled && !enabledHere)
        {
            info.OutgoingWebhookEnabled = true;
            info.OutgoingWebhookEnabledEnvironment = environment;
        }
        else if (!enabled && enabledHere)
        {
            info.OutgoingWebhookEnabled = false;
            info.OutgoingWebhookEnabledEnvironment = string.Empty;
        }
    }
}

/// <summary>
/// Creates an outgoing webhook, then opens its General tab.
/// </summary>
[UIEvaluatePermission(SystemPermissions.CREATE)]
internal sealed class OutgoingWebhookCreatePage(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    IInfoProvider<OutgoingWebhookInfo> provider,
    IWebhookComponentRegistry registry,
    IPageLinkGenerator pageLinkGenerator,
    IOptions<KenticoLabsWebhooksOptions> options)
    : ModelEditPage<OutgoingWebhookGeneralModel>(formItemCollectionProvider, formDataBinder)
{
    private OutgoingWebhookGeneralModel? model;

    protected override OutgoingWebhookGeneralModel Model => model ??= new();

    public override Task ConfigurePage()
    {
        PageConfiguration.Headline = "New outgoing webhook";
        PageConfiguration.SubmitConfiguration.Label = "Create";
        return base.ConfigurePage();
    }

    [PageCommand(Permission = SystemPermissions.CREATE)]
    public override Task<ICommandResponse> Submit(FormSubmissionCommandArguments args) => base.Submit(args);

    [PageCommand(Permission = SystemPermissions.CREATE)]
    public override Task<ICommandResponse<FormChangeResult>> Change(FormChangeCommandArguments args) => base.Change(args);

    protected override async Task<ICommandResponse> ProcessFormData(OutgoingWebhookGeneralModel model, ICollection<IFormItem> formItems)
    {
        var info = new OutgoingWebhookInfo();
        string? error = OutgoingWebhookGeneral.Apply(model, info, provider, registry, options.Value.EnvironmentName ?? string.Empty);
        if (error is not null)
        {
            return ResponseFrom(new FormSubmissionResult(FormSubmissionStatus.ValidationFailure)).AddErrorMessage(error);
        }

        await provider.SetAsync(info);

        string path = pageLinkGenerator.GetPath<OutgoingWebhookGeneralPage>(new PageParameterValues
        {
            { typeof(OutgoingWebhookEditSection), info.OutgoingWebhookID },
        });

        return NavigateTo(path).AddSuccessMessage("Outgoing webhook created. Generate its signing secret on the Authentication tab.");
    }
}

/// <summary>
/// Side navigation of one outgoing webhook.
/// </summary>
internal sealed class OutgoingWebhookEditSection : EditSectionPage<OutgoingWebhookInfo>
{
}

/// <summary>
/// General tab: name, target, transformer, enabled, delivery options.
/// </summary>
internal sealed class OutgoingWebhookGeneralPage(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    IInfoProvider<OutgoingWebhookInfo> provider,
    IWebhookComponentRegistry registry,
    IOptions<KenticoLabsWebhooksOptions> options,
    IWebhookSecretProtector protector)
    : WebhookTabEditPage<OutgoingWebhookInfo, OutgoingWebhookGeneralModel>(formItemCollectionProvider, formDataBinder, provider)
{
    [PageParameter(typeof(IntPageModelBinder), typeof(OutgoingWebhookEditSection))]
    public int ObjectId { get; set; }

    protected override int WebhookId => ObjectId;

    private string Environment => options.Value.EnvironmentName ?? string.Empty;

    public override async Task ConfigurePage()
    {
        await base.ConfigurePage();

        var info = Info;
        if (info is null)
        {
            return;
        }

        if (info.OutgoingWebhookEnabled && !WebhookListingCells.IsEnabledHere(true, info.OutgoingWebhookEnabledEnvironment, Environment))
        {
            PageConfiguration.Callouts.Add(new CalloutConfiguration
            {
                Headline = "Disabled in this environment",
                Content = string.IsNullOrEmpty(info.OutgoingWebhookEnabledEnvironment)
                    ? "This webhook is enabled in another environment (restored through CI/CD). Nothing is sent or accepted until it is enabled here: select Enabled and save, or use \"Enable in this environment\" in the listing."
                    : $"This webhook was enabled in the '{info.OutgoingWebhookEnabledEnvironment}' environment. Nothing is sent or accepted until it is enabled here: select Enabled and save, or use \"Enable in this environment\" in the listing.",
                Type = CalloutType.FriendlyWarning,
                Placement = CalloutPlacement.OnDesk,
            });
        }

        if (!string.IsNullOrEmpty(info.OutgoingWebhookSigningSecret) && !protector.TryUnprotect(info.OutgoingWebhookSigningSecret, out _))
        {
            PageConfiguration.Callouts.Add(WebhookSecretCallouts.CannotDecrypt("signing secret"));
        }

        if (string.IsNullOrEmpty(info.OutgoingWebhookSigningSecret))
        {
            PageConfiguration.Callouts.Add(new CalloutConfiguration
            {
                Headline = "No signing secret",
                Content = "Requests can't be signed until a signing secret is generated on the Authentication tab.",
                Type = CalloutType.FriendlyWarning,
                Placement = CalloutPlacement.OnDesk,
            });
        }
    }

    protected override OutgoingWebhookGeneralModel CreateModel(OutgoingWebhookInfo info) => OutgoingWebhookGeneral.ToModel(info, Environment);

    protected override Task<string?> ApplyModel(OutgoingWebhookGeneralModel model, OutgoingWebhookInfo info) =>
        Task.FromResult(OutgoingWebhookGeneral.Apply(model, info, InfoProvider, registry, Environment));

    protected override Task<string> GetObjectDisplayName(OutgoingWebhookGeneralModel model) => Task.FromResult(model.Name);
}

/// <summary>
/// Filters tab: event types and content type, channel, workspace, object type, and form filters.
/// </summary>
internal sealed class OutgoingWebhookFiltersPage(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    IInfoProvider<OutgoingWebhookInfo> provider)
    : WebhookTabEditPage<OutgoingWebhookInfo, OutgoingWebhookFiltersModel>(formItemCollectionProvider, formDataBinder, provider)
{
    [PageParameter(typeof(IntPageModelBinder), typeof(OutgoingWebhookEditSection))]
    public int ObjectId { get; set; }

    protected override int WebhookId => ObjectId;

    protected override OutgoingWebhookFiltersModel CreateModel(OutgoingWebhookInfo info)
    {
        var events = WebhookCodeNameList.Parse(info.OutgoingWebhookEventTypes);
        return new OutgoingWebhookFiltersModel
        {
            EventTypes = [.. events.Where(WebhookEventTypes.IsBuiltIn)],
            CustomEventNames = string.Join(", ", events
                .Where(e => e.StartsWith(WebhookEventTypes.CUSTOM_PREFIX, StringComparison.Ordinal))
                .Select(e => e[WebhookEventTypes.CUSTOM_PREFIX.Length..])),
            ContentTypes = WebhookCodeNameList.Parse(info.OutgoingWebhookContentTypes),
            Channels = WebhookCodeNameList.Parse(info.OutgoingWebhookChannels),
            Workspaces = WebhookCodeNameList.Parse(info.OutgoingWebhookWorkspaces),
            ObjectTypes = WebhookCodeNameList.Parse(info.OutgoingWebhookObjectTypes),
            Forms = WebhookCodeNameList.Parse(info.OutgoingWebhookForms),
        };
    }

    protected override Task<string?> ApplyModel(OutgoingWebhookFiltersModel model, OutgoingWebhookInfo info)
    {
        var events = (model.EventTypes ?? []).Where(WebhookEventTypes.IsBuiltIn)
            .Concat(WebhookEventTypes.ParseCustomNames(model.CustomEventNames).Select(n => WebhookEventTypes.CUSTOM_PREFIX + n));

        info.OutgoingWebhookEventTypes = WebhookCodeNameList.Serialize(events);
        info.OutgoingWebhookContentTypes = WebhookCodeNameList.Serialize(model.ContentTypes);
        info.OutgoingWebhookChannels = WebhookCodeNameList.Serialize(model.Channels);
        info.OutgoingWebhookWorkspaces = WebhookCodeNameList.Serialize(model.Workspaces);
        info.OutgoingWebhookObjectTypes = WebhookCodeNameList.Serialize(model.ObjectTypes);
        info.OutgoingWebhookForms = WebhookCodeNameList.Serialize(model.Forms);

        return Task.FromResult<string?>(null);
    }
}

/// <summary>
/// Authentication tab: signing secret (generate/rotate, shown once) and the write-only target credential.
/// Changing secrets needs <see cref="WebhooksPermissions.MANAGE_SECRETS"/>.
/// </summary>
internal sealed class OutgoingWebhookAuthenticationPage(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    IInfoProvider<OutgoingWebhookInfo> provider,
    WebhookSecretManager secretManager,
    IUIPermissionEvaluator permissionEvaluator)
    : WebhookTabEditPage<OutgoingWebhookInfo, OutgoingWebhookAuthenticationModel>(formItemCollectionProvider, formDataBinder, provider)
{
    [PageParameter(typeof(IntPageModelBinder), typeof(OutgoingWebhookEditSection))]
    public int ObjectId { get; set; }

    protected override int WebhookId => ObjectId;

    protected override OutgoingWebhookAuthenticationModel CreateModel(OutgoingWebhookInfo info) => new()
    {
        WebhookId = info.OutgoingWebhookID,
        TargetAuthType = string.IsNullOrEmpty(info.OutgoingWebhookTargetAuthType) ? nameof(WebhookTargetAuthType.None) : info.OutgoingWebhookTargetAuthType,
        TargetAuthHeaderName = info.OutgoingWebhookTargetAuthHeaderName,
    };

    protected override async Task<ICollection<IFormItem>> GetFormItems()
    {
        var items = await base.GetFormItems();
        var info = Info;
        var credential = items.OfType<IFormComponent>().FirstOrDefault(c => c.Name == nameof(OutgoingWebhookAuthenticationModel.TargetCredential));
        if (credential?.Properties is { } properties && info is not null)
        {
            properties.ExplanationText = string.IsNullOrEmpty(info.OutgoingWebhookTargetCredential)
                ? CREDENTIAL_NOT_SET
                : CredentialSet(info.OutgoingWebhookTargetCredentialSetWhen);
        }

        return items;
    }

    protected override async Task<string?> ApplyModel(OutgoingWebhookAuthenticationModel model, OutgoingWebhookInfo info)
    {
        if (!Enum.TryParse<WebhookTargetAuthType>(model.TargetAuthType, out var authType))
        {
            return "Choose a target authentication type.";
        }

        if (authType == WebhookTargetAuthType.Header && string.IsNullOrWhiteSpace(model.TargetAuthHeaderName))
        {
            return "Enter the header name for the credential.";
        }

        bool credentialEntered = authType != WebhookTargetAuthType.None && !string.IsNullOrEmpty(model.TargetCredential);
        bool credentialCleared = authType == WebhookTargetAuthType.None && !string.IsNullOrEmpty(info.OutgoingWebhookTargetCredential);
        if ((credentialEntered || credentialCleared) && !(await permissionEvaluator.Evaluate(WebhooksPermissions.MANAGE_SECRETS)).Succeeded)
        {
            return "Changing the target credential needs the 'Manage secrets' permission.";
        }

        if (authType == WebhookTargetAuthType.Basic && credentialEntered && !model.TargetCredential.Contains(':', StringComparison.Ordinal))
        {
            return "Enter the basic authentication credential as user:password.";
        }

        info.OutgoingWebhookTargetAuthType = authType.ToString();
        info.OutgoingWebhookTargetAuthHeaderName = authType == WebhookTargetAuthType.Header ? model.TargetAuthHeaderName.Trim() : string.Empty;
        if (credentialEntered)
        {
            secretManager.SetTargetCredential(info, model.TargetCredential);
        }
        else if (credentialCleared)
        {
            secretManager.SetTargetCredential(info, null);
        }

        return null;
    }

    // The credential is write-only: never send it back to the form.
    protected override void OnSaved(OutgoingWebhookInfo info, ICollection<IFormItem> formItems)
    {
        var credential = formItems.OfType<IFormComponent>().FirstOrDefault(c => c.Name == nameof(OutgoingWebhookAuthenticationModel.TargetCredential));
        credential?.SetObjectValue(string.Empty);
        if (credential?.Properties is { } properties)
        {
            properties.ExplanationText = string.IsNullOrEmpty(info.OutgoingWebhookTargetCredential)
                ? CREDENTIAL_NOT_SET
                : CredentialSet(info.OutgoingWebhookTargetCredentialSetWhen);
        }
    }

    private const string CREDENTIAL_NOT_SET = "Bearer token, user:password, or header value. Stored encrypted and never shown.";

    private static string CredentialSet(DateTime setWhen) =>
        $"A credential is set ({FormatDate(setWhen)}). It is never shown. Enter a new value to replace it; leave empty to keep it.";

    private static string FormatDate(DateTime value) =>
        value == DateTimeHelper.ZERO_TIME ? "date unknown" : "set on " + value.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>
/// Notifications tab: users notified when the webhook is blocked.
/// </summary>
internal sealed class OutgoingWebhookNotificationsPage(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    IInfoProvider<OutgoingWebhookInfo> provider)
    : WebhookTabEditPage<OutgoingWebhookInfo, OutgoingWebhookNotificationsModel>(formItemCollectionProvider, formDataBinder, provider)
{
    [PageParameter(typeof(IntPageModelBinder), typeof(OutgoingWebhookEditSection))]
    public int ObjectId { get; set; }

    protected override int WebhookId => ObjectId;

    protected override OutgoingWebhookNotificationsModel CreateModel(OutgoingWebhookInfo info) => new()
    {
        NotifyUserGuids = WebhookCodeNameList.Parse(info.OutgoingWebhookNotifyUserGuids),
    };

    protected override Task<string?> ApplyModel(OutgoingWebhookNotificationsModel model, OutgoingWebhookInfo info)
    {
        info.OutgoingWebhookNotifyUserGuids = WebhookCodeNameList.Serialize(model.NotifyUserGuids);
        return Task.FromResult<string?>(null);
    }
}

/// <summary>
/// Settings tab: transformer settings (D9).
/// </summary>
internal sealed class OutgoingWebhookSettingsPage(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    IInfoProvider<OutgoingWebhookInfo> provider,
    IWebhookComponentRegistry registry)
    : WebhookSettingsEditPage<OutgoingWebhookInfo>(formItemCollectionProvider, formDataBinder, provider)
{
    [PageParameter(typeof(IntPageModelBinder), typeof(OutgoingWebhookEditSection))]
    public int ObjectId { get; set; }

    protected override int WebhookId => ObjectId;

    protected override string ComponentNoun => "transformer";

    protected override string GetComponentCodeName(OutgoingWebhookInfo info) => info.OutgoingWebhookTransformerCodeName;

    protected override WebhookComponentDescriptor? FindComponent(string codeName) => registry.FindOutgoingTransformer(codeName);

    protected override string GetSettingsJson(OutgoingWebhookInfo info) => info.OutgoingWebhookSettingsJson;

    protected override void SetSettingsJson(OutgoingWebhookInfo info, string json) => info.OutgoingWebhookSettingsJson = json;
}

/// <summary>
/// Call log tab: delivery attempts of the webhook.
/// </summary>
internal sealed class OutgoingWebhookCallLogPage(IOptions<KenticoLabsWebhooksOptions> options) : WebhookCallLogListingPage(options)
{
    [PageParameter(typeof(IntPageModelBinder), typeof(OutgoingWebhookEditSection))]
    public int ObjectId { get; set; }

    protected override int WebhookId => ObjectId;

    protected override WebhookCallDirection Direction => WebhookCallDirection.Outgoing;

    protected override void AddDetailRowAction() =>
        PageConfiguration.AddEditRowAction<CallLog.OutgoingWebhookCallLogDetailPage>(parameters: new PageParameterValues { { typeof(OutgoingWebhookEditSection), ObjectId } });
}

/// <summary>
/// Change history tab.
/// </summary>
internal sealed class OutgoingWebhookChangeHistoryPage : WebhookChangeHistoryListingPage
{
    [PageParameter(typeof(IntPageModelBinder), typeof(OutgoingWebhookEditSection))]
    public int ObjectId { get; set; }

    protected override int WebhookId => ObjectId;

    protected override WebhookKind Kind => WebhookKind.Outgoing;

    protected override string ColumnPrefix => "OutgoingWebhook";
}
