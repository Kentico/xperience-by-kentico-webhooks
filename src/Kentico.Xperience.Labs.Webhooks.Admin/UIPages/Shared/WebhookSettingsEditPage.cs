using System.Text.Json;

using CMS.DataEngine;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Admin.Base.Forms;
using Kentico.Xperience.Admin.Base.Forms.Internal;
using Kentico.Xperience.Labs.Webhooks.Admin.Components;

namespace Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Shared;

/// <summary>
/// Settings tab (D9): edits the settings of the webhook's processor or transformer. The form is built at runtime from the
/// component's registered settings type (<see cref="WebhookComponentDescriptor.SettingsType"/>): its properties and their
/// form component attributes, as on any model-based edit page. The values are stored as JSON on the webhook.
/// </summary>
internal abstract class WebhookSettingsEditPage<TInfo>(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    IInfoProvider<TInfo> infoProvider)
    : WebhookTabEditPage<TInfo, object>(formItemCollectionProvider, formDataBinder, infoProvider)
    where TInfo : AbstractInfoBase<TInfo>, IInfoWithId, new()
{
    private bool settingsUnreadable;

    /// <summary>
    /// "processor" or "transformer".
    /// </summary>
    protected abstract string ComponentNoun { get; }

    protected abstract string GetComponentCodeName(TInfo info);

    protected abstract WebhookComponentDescriptor? FindComponent(string codeName);

    protected abstract string GetSettingsJson(TInfo info);

    protected abstract void SetSettingsJson(TInfo info, string json);

    public override async Task ConfigurePage()
    {
        await base.ConfigurePage();

        var info = Info;
        if (info is null)
        {
            return;
        }

        string codeName = GetComponentCodeName(info);
        var descriptor = FindComponent(codeName);

        if (descriptor is null)
        {
            PageConfiguration.SubmitConfiguration.Visible = false;
            AddCallout($"The {ComponentNoun} '{codeName}' is not registered in this application. Register it in code or choose another {ComponentNoun} on the General tab.", CalloutType.FriendlyWarning);
        }
        else if (descriptor.SettingsType is null)
        {
            PageConfiguration.SubmitConfiguration.Visible = false;
        }
        else if (settingsUnreadable)
        {
            AddCallout($"The stored settings do not match the settings of '{descriptor.DisplayName}'. The form shows default values; saving replaces the stored settings.", CalloutType.FriendlyWarning);
        }
    }

    protected override object CreateModel(TInfo info)
    {
        var descriptor = FindComponent(GetComponentCodeName(info));
        var settingsType = descriptor?.SettingsType;
        if (settingsType is null)
        {
            return new NoSettingsModel
            {
                Message = descriptor is null
                    ? $"The {ComponentNoun} is not registered."
                    : $"The {ComponentNoun} '{descriptor.DisplayName}' has no settings.",
            };
        }

        try
        {
            return WebhookSettingsSerializer.Deserialize(GetSettingsJson(info), settingsType);
        }
        catch (JsonException)
        {
            settingsUnreadable = true;
            return WebhookSettingsSerializer.Deserialize(null, settingsType);
        }
    }

    protected override Task<string?> ApplyModel(object model, TInfo info)
    {
        if (model is NoSettingsModel)
        {
            return Task.FromResult<string?>($"The {ComponentNoun} has no settings.");
        }

        var settingsType = FindComponent(GetComponentCodeName(info))?.SettingsType;
        if (settingsType is null || !settingsType.IsInstanceOfType(model))
        {
            return Task.FromResult<string?>($"The {ComponentNoun} changed since the page was opened. Reload the page.");
        }

        SetSettingsJson(info, WebhookSettingsSerializer.Serialize(model));
        return Task.FromResult<string?>(null);
    }

    private void AddCallout(string content, CalloutType type) =>
        PageConfiguration.Callouts.Add(new CalloutConfiguration { Content = content, Type = type, Placement = CalloutPlacement.OnDesk });

    /// <summary>
    /// Shown instead of a form when the component has no settings.
    /// </summary>
    internal sealed class NoSettingsModel
    {
        [TextWithLabelComponent(Label = "Settings")]
        public string Message { get; set; } = string.Empty;
    }
}
