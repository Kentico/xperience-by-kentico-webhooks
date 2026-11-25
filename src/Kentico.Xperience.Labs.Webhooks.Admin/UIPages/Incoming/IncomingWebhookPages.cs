using CMS.DataEngine;
using CMS.Membership;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.Forms;
using Kentico.Xperience.Admin.Base.Forms.Internal;
using Kentico.Xperience.Labs.Webhooks.Admin.Components;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Incoming;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Incoming;
using Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Shared;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

[assembly: UIPage(typeof(IncomingWebhookListingPage), "create", typeof(IncomingWebhookCreatePage), "New incoming webhook", TemplateNames.EDIT, UIPageOrder.NoOrder)]
[assembly: UIPage(typeof(IncomingWebhookListingPage), PageParameterConstants.PARAMETERIZED_SLUG, typeof(IncomingWebhookEditSection), "Edit", TemplateNames.SECTION_LAYOUT, UIPageOrder.NoOrder)]
[assembly: UIPage(typeof(IncomingWebhookEditSection), "general", typeof(IncomingWebhookGeneralPage), "General", TemplateNames.EDIT, WebhookTabOrder.GENERAL)]
[assembly: UIPage(typeof(IncomingWebhookEditSection), "authentication", typeof(IncomingWebhookAuthenticationPage), "Authentication", TemplateNames.EDIT, WebhookTabOrder.AUTHENTICATION)]
[assembly: UIPage(typeof(IncomingWebhookEditSection), "settings", typeof(IncomingWebhookSettingsPage), "Settings", TemplateNames.EDIT, WebhookTabOrder.SETTINGS)]
[assembly: UIPage(typeof(IncomingWebhookEditSection), "call-log", typeof(IncomingWebhookCallLogPage), "Call log", TemplateNames.LISTING, WebhookTabOrder.CALL_LOG)]
[assembly: UIPage(typeof(IncomingWebhookEditSection), "change-history", typeof(IncomingWebhookChangeHistoryPage), "Change history", TemplateNames.LISTING, WebhookTabOrder.CHANGE_HISTORY)]

namespace Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Incoming;

/// <summary>
/// Maps the General model to and from <see cref="IncomingWebhookInfo"/> (create page and General tab).
/// </summary>
internal static class IncomingWebhookGeneral
{
    public static TModel ToModel<TModel>(IncomingWebhookInfo info, string environment)
        where TModel : IncomingWebhookGeneralModel, new() => new()
        {
            Name = info.IncomingWebhookName,
            CodeName = info.IncomingWebhookCodeName,
            Description = info.IncomingWebhookDescription,
            ProcessorCodeName = info.IncomingWebhookProcessorCodeName,
            ProcessingMode = string.IsNullOrEmpty(info.IncomingWebhookProcessingMode) ? nameof(WebhookProcessingMode.Queued) : info.IncomingWebhookProcessingMode,
            Enabled = WebhookListingCells.IsEnabledHere(info.IncomingWebhookEnabled, info.IncomingWebhookEnabledEnvironment, environment),
            RateLimitPerMinute = info.IncomingWebhookRateLimitPerMinute,
            MaxPayloadBytes = info.IncomingWebhookMaxPayloadBytes,
        };

    /// <summary>
    /// Applies the model; returns an error message or <see langword="null"/>.
    /// </summary>
    public static string? Apply(IncomingWebhookGeneralModel model, IncomingWebhookInfo info, IInfoProvider<IncomingWebhookInfo> provider, IWebhookComponentRegistry registry, string environment)
    {
        string codeName = model.CodeName.Trim();
        bool duplicate = provider.Get()
            .WhereEquals(nameof(IncomingWebhookInfo.IncomingWebhookCodeName), codeName)
            .WhereNotEquals(nameof(IncomingWebhookInfo.IncomingWebhookID), info.IncomingWebhookID)
            .Count > 0;
        if (duplicate)
        {
            return $"An incoming webhook with code name '{codeName}' already exists.";
        }

        if (registry.FindIncomingProcessor(model.ProcessorCodeName) is null)
        {
            return $"The processor '{model.ProcessorCodeName}' is not registered.";
        }

        if (!Enum.TryParse<WebhookProcessingMode>(model.ProcessingMode, out var mode))
        {
            return "Choose a processing mode.";
        }

        info.IncomingWebhookName = model.Name.Trim();
        info.IncomingWebhookCodeName = codeName;
        info.IncomingWebhookDescription = model.Description ?? string.Empty;
        info.IncomingWebhookProcessorCodeName = model.ProcessorCodeName;
        info.IncomingWebhookProcessingMode = mode.ToString();
        info.IncomingWebhookRateLimitPerMinute = model.RateLimitPerMinute;
        info.IncomingWebhookMaxPayloadBytes = model.MaxPayloadBytes;

        bool enabledHere = WebhookListingCells.IsEnabledHere(info.IncomingWebhookEnabled, info.IncomingWebhookEnabledEnvironment, environment);
        if (model.Enabled && !enabledHere)
        {
            info.IncomingWebhookEnabled = true;
            info.IncomingWebhookEnabledEnvironment = environment;
        }
        else if (!model.Enabled && enabledHere)
        {
            info.IncomingWebhookEnabled = false;
            info.IncomingWebhookEnabledEnvironment = string.Empty;
        }

        return null;
    }

    /// <summary>
    /// Endpoint URL on the host of the current (administration) request.
    /// </summary>
    public static string EndpointUrl(HttpContext? context, Guid webhookGuid)
    {
        var request = context?.Request;
        string baseUrl = request is null ? string.Empty : $"{request.Scheme}://{request.Host}{request.PathBase}";
        return IncomingWebhookEndpoint.GetUrl(baseUrl, webhookGuid);
    }
}

/// <summary>
/// Creates an incoming webhook, then opens its General tab (with the endpoint URL).
/// </summary>
[UIEvaluatePermission(SystemPermissions.CREATE)]
internal sealed class IncomingWebhookCreatePage(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    IInfoProvider<IncomingWebhookInfo> provider,
    IWebhookComponentRegistry registry,
    IPageLinkGenerator pageLinkGenerator,
    IOptions<KenticoLabsWebhooksOptions> options)
    : ModelEditPage<IncomingWebhookGeneralModel>(formItemCollectionProvider, formDataBinder)
{
    private IncomingWebhookGeneralModel? model;

    protected override IncomingWebhookGeneralModel Model => model ??= new();

    public override Task ConfigurePage()
    {
        PageConfiguration.Headline = "New incoming webhook";
        PageConfiguration.SubmitConfiguration.Label = "Create";
        return base.ConfigurePage();
    }

    [PageCommand(Permission = SystemPermissions.CREATE)]
    public override Task<ICommandResponse> Submit(FormSubmissionCommandArguments args) => base.Submit(args);

    [PageCommand(Permission = SystemPermissions.CREATE)]
    public override Task<ICommandResponse<FormChangeResult>> Change(FormChangeCommandArguments args) => base.Change(args);

    protected override async Task<ICommandResponse> ProcessFormData(IncomingWebhookGeneralModel model, ICollection<IFormItem> formItems)
    {
        var info = new IncomingWebhookInfo();
        string? error = IncomingWebhookGeneral.Apply(model, info, provider, registry, options.Value.EnvironmentName ?? string.Empty);
        if (error is not null)
        {
            return ResponseFrom(new FormSubmissionResult(FormSubmissionStatus.ValidationFailure)).AddErrorMessage(error);
        }

        await provider.SetAsync(info);

        string path = pageLinkGenerator.GetPath<IncomingWebhookGeneralPage>(new PageParameterValues
        {
            { typeof(IncomingWebhookEditSection), info.IncomingWebhookID },
        });

        return NavigateTo(path).AddSuccessMessage("Incoming webhook created. Generate its signing secret or API key on the Authentication tab.");
    }
}

/// <summary>
/// Side navigation of one incoming webhook.
/// </summary>
internal sealed class IncomingWebhookEditSection : EditSectionPage<IncomingWebhookInfo>
{
}

/// <summary>
/// General tab: endpoint URL, name, processor, processing mode, enabled, limits.
/// </summary>
internal sealed class IncomingWebhookGeneralPage(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    IInfoProvider<IncomingWebhookInfo> provider,
    IWebhookComponentRegistry registry,
    IOptions<KenticoLabsWebhooksOptions> options,
    IHttpContextAccessor httpContextAccessor,
    Security.IWebhookSecretProtector protector)
    : WebhookTabEditPage<IncomingWebhookInfo, IncomingWebhookEditGeneralModel>(formItemCollectionProvider, formDataBinder, provider)
{
    [PageParameter(typeof(IntPageModelBinder), typeof(IncomingWebhookEditSection))]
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

        if (info.IncomingWebhookEnabled && !WebhookListingCells.IsEnabledHere(true, info.IncomingWebhookEnabledEnvironment, Environment))
        {
            PageConfiguration.Callouts.Add(new CalloutConfiguration
            {
                Headline = "Disabled in this environment",
                Content = string.IsNullOrEmpty(info.IncomingWebhookEnabledEnvironment)
                    ? "This webhook is enabled in another environment (restored through CI/CD). Nothing is sent or accepted until it is enabled here: select Enabled and save, or use \"Enable in this environment\" in the listing."
                    : $"This webhook was enabled in the '{info.IncomingWebhookEnabledEnvironment}' environment. Nothing is sent or accepted until it is enabled here: select Enabled and save, or use \"Enable in this environment\" in the listing.",
                Type = CalloutType.FriendlyWarning,
                Placement = CalloutPlacement.OnDesk,
            });
        }

        bool apiKey = string.Equals(info.IncomingWebhookAuthType, nameof(WebhookAuthType.ApiKey), StringComparison.Ordinal);
        if (!apiKey && !string.IsNullOrEmpty(info.IncomingWebhookSigningSecret) && !protector.TryUnprotect(info.IncomingWebhookSigningSecret, Security.WebhookSecretContext.For(info, nameof(IncomingWebhookInfo.IncomingWebhookSigningSecret)), out _))
        {
            PageConfiguration.Callouts.Add(WebhookSecretCallouts.CannotDecrypt("signing secret"));
        }

        if (apiKey ? string.IsNullOrEmpty(info.IncomingWebhookApiKeyHash) : string.IsNullOrEmpty(info.IncomingWebhookSigningSecret))
        {
            PageConfiguration.Callouts.Add(new CalloutConfiguration
            {
                Headline = apiKey ? "No API key" : "No signing secret",
                Content = "Calls are rejected until one is generated on the Authentication tab.",
                Type = CalloutType.FriendlyWarning,
                Placement = CalloutPlacement.OnDesk,
            });
        }
    }

    protected override IncomingWebhookEditGeneralModel CreateModel(IncomingWebhookInfo info)
    {
        var model = IncomingWebhookGeneral.ToModel<IncomingWebhookEditGeneralModel>(info, Environment);
        model.EndpointUrl = IncomingWebhookGeneral.EndpointUrl(httpContextAccessor.HttpContext, info.IncomingWebhookGUID);
        return model;
    }

    protected override Task<string?> ApplyModel(IncomingWebhookEditGeneralModel model, IncomingWebhookInfo info) =>
        Task.FromResult(IncomingWebhookGeneral.Apply(model, info, InfoProvider, registry, Environment));

    protected override Task<string> GetObjectDisplayName(IncomingWebhookEditGeneralModel model) => Task.FromResult(model.Name);
}

/// <summary>
/// Authentication tab: auth type, signing secret or API key (generate/rotate, shown once), API key header, IP allowlist.
/// </summary>
internal sealed class IncomingWebhookAuthenticationPage(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    IInfoProvider<IncomingWebhookInfo> provider)
    : WebhookTabEditPage<IncomingWebhookInfo, IncomingWebhookAuthenticationModel>(formItemCollectionProvider, formDataBinder, provider)
{
    [PageParameter(typeof(IntPageModelBinder), typeof(IncomingWebhookEditSection))]
    public int ObjectId { get; set; }

    protected override int WebhookId => ObjectId;

    protected override IncomingWebhookAuthenticationModel CreateModel(IncomingWebhookInfo info) => new()
    {
        WebhookId = info.IncomingWebhookID,
        AuthType = string.IsNullOrEmpty(info.IncomingWebhookAuthType) ? nameof(WebhookAuthType.StandardWebhooks) : info.IncomingWebhookAuthType,
        ApiKeyHeaderName = info.IncomingWebhookApiKeyHeaderName,
        IpAllowlist = info.IncomingWebhookIpAllowlist,
    };

    protected override Task<string?> ApplyModel(IncomingWebhookAuthenticationModel model, IncomingWebhookInfo info)
    {
        if (!Enum.TryParse<WebhookAuthType>(model.AuthType, out var authType))
        {
            return Task.FromResult<string?>("Choose an authentication type.");
        }

        if (!Security.IpAllowlist.TryParse(model.IpAllowlist, out _, out string? error))
        {
            return Task.FromResult(error);
        }

        info.IncomingWebhookAuthType = authType.ToString();
        info.IncomingWebhookApiKeyHeaderName = authType == WebhookAuthType.ApiKey ? model.ApiKeyHeaderName.Trim() : info.IncomingWebhookApiKeyHeaderName;
        info.IncomingWebhookIpAllowlist = NormalizeLines(model.IpAllowlist);

        return Task.FromResult<string?>(null);
    }

    private static string NormalizeLines(string? text) =>
        string.Join("\n", (text ?? string.Empty).Split(['\n', '\r', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
}

/// <summary>
/// Settings tab: processor settings (D9).
/// </summary>
internal sealed class IncomingWebhookSettingsPage(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    IInfoProvider<IncomingWebhookInfo> provider,
    IWebhookComponentRegistry registry)
    : WebhookSettingsEditPage<IncomingWebhookInfo>(formItemCollectionProvider, formDataBinder, provider)
{
    [PageParameter(typeof(IntPageModelBinder), typeof(IncomingWebhookEditSection))]
    public int ObjectId { get; set; }

    protected override int WebhookId => ObjectId;

    protected override string ComponentNoun => "processor";

    protected override string GetComponentCodeName(IncomingWebhookInfo info) => info.IncomingWebhookProcessorCodeName;

    protected override WebhookComponentDescriptor? FindComponent(string codeName) => registry.FindIncomingProcessor(codeName);

    protected override string GetSettingsJson(IncomingWebhookInfo info) => info.IncomingWebhookSettingsJson;

    protected override void SetSettingsJson(IncomingWebhookInfo info, string json) => info.IncomingWebhookSettingsJson = json;
}

/// <summary>
/// Call log tab: calls received by the webhook.
/// </summary>
internal sealed class IncomingWebhookCallLogPage(IOptions<KenticoLabsWebhooksOptions> options) : WebhookCallLogListingPage(options)
{
    [PageParameter(typeof(IntPageModelBinder), typeof(IncomingWebhookEditSection))]
    public int ObjectId { get; set; }

    protected override int WebhookId => ObjectId;

    protected override WebhookCallDirection Direction => WebhookCallDirection.Incoming;

    protected override void AddDetailRowAction() =>
        PageConfiguration.AddEditRowAction<CallLog.IncomingWebhookCallLogDetailPage>(parameters: new PageParameterValues { { typeof(IncomingWebhookEditSection), ObjectId } });
}

/// <summary>
/// Change history tab.
/// </summary>
internal sealed class IncomingWebhookChangeHistoryPage : WebhookChangeHistoryListingPage
{
    [PageParameter(typeof(IntPageModelBinder), typeof(IncomingWebhookEditSection))]
    public int ObjectId { get; set; }

    protected override int WebhookId => ObjectId;

    protected override WebhookKind Kind => WebhookKind.Incoming;

    protected override string ColumnPrefix => "IncomingWebhook";
}
