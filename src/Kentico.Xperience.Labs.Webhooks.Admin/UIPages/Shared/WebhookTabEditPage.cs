using CMS.DataEngine;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Admin.Base.Forms;
using Kentico.Xperience.Admin.Base.Forms.Internal;

namespace Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Shared;

/// <summary>
/// Model-based edit page of one webhook tab. Builds the model from the stored webhook and applies the submitted model back.
/// Saving needs the Update permission (default of the edit template).
/// </summary>
/// <typeparam name="TInfo">Webhook object type.</typeparam>
/// <typeparam name="TModel">Form model.</typeparam>
internal abstract class WebhookTabEditPage<TInfo, TModel>(
    IFormItemCollectionProvider formItemCollectionProvider,
    IFormDataBinder formDataBinder,
    IInfoProvider<TInfo> infoProvider)
    : ModelEditPage<TModel>(formItemCollectionProvider, formDataBinder)
    where TInfo : AbstractInfoBase<TInfo>, IInfoWithId, new()
    where TModel : class, new()
{
    private TModel? model;

    /// <summary>
    /// ID of the edited webhook (page parameter of the edit section).
    /// </summary>
    protected abstract int WebhookId { get; }

    protected IInfoProvider<TInfo> InfoProvider { get; } = infoProvider;

    protected override TModel Model => model ??= Info is null ? new TModel() : CreateModel(Info);

    /// <summary>
    /// The edited webhook, or <see langword="null"/> when it does not exist.
    /// </summary>
    protected TInfo? Info { get => field ??= InfoProvider.Get(WebhookId); private set; }

    /// <summary>
    /// Builds the form model from the stored webhook.
    /// </summary>
    protected abstract TModel CreateModel(TInfo info);

    /// <summary>
    /// Applies the submitted model to a freshly loaded webhook. Returns an error message to stop the save, or <see langword="null"/>.
    /// </summary>
    protected abstract Task<string?> ApplyModel(TModel model, TInfo info);

    public override Task<PageValidationResult> ValidatePage() =>
        Task.FromResult(new PageValidationResult { IsValid = Info is not null, ErrorMessageKey = "base.forms.error.objectnotinitialized" });

    protected override async Task<ICommandResponse> ProcessFormData(TModel model, ICollection<IFormItem> formItems)
    {
        // Reload: secrets may have been generated on this page since it was opened.
        var current = await InfoProvider.GetAsync(WebhookId);
        if (current is null)
        {
            return ResponseFrom(new FormSubmissionResult(FormSubmissionStatus.Error)).AddErrorMessage("The webhook no longer exists.");
        }

        string? error = await ApplyModel(model, current);
        if (error is not null)
        {
            return ResponseFrom(new FormSubmissionResult(FormSubmissionStatus.ValidationFailure)).AddErrorMessage(error);
        }

        if (current.HasChanged)
        {
            await InfoProvider.SetAsync(current);
        }

        Info = current;
        OnSaved(current, formItems);
        return await base.ProcessFormData(model, formItems);
    }

    /// <summary>
    /// Called after a successful save, before the form items are returned to the client (for example to clear write-only fields).
    /// </summary>
    protected virtual void OnSaved(TInfo info, ICollection<IFormItem> formItems)
    {
    }
}
