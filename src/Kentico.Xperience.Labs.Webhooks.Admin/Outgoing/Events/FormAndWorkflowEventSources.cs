using CMS.ContentWorkflowEngine;
using CMS.OnlineForms;
using CMS.Websites.Routing;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Outgoing.Events;

/// <summary>
/// <c>form.submitted</c> from <see cref="BizFormItemEvents"/> Insert. The channel is the website channel of the current
/// request, when there is one (submissions from the live site).
/// </summary>
internal sealed class FormEventSource(IWebhookEventDispatcher dispatcher, IServiceProvider services)
{
    public void Register() => BizFormItemEvents.Insert.After += (_, e) => Raise(e.Item);

    private void Raise(BizFormItem? item)
    {
        if (item is null || !dispatcher.HasSubscribers(WebhookEventTypes.FORM_SUBMITTED))
        {
            return;
        }

        var form = item.BizFormInfo;
        string formName = form?.FormName ?? item.BizFormClassName;
        string? channel = CurrentWebsiteChannel();

        dispatcher.Raise(
            new WebhookEventFacts(WebhookEventTypes.FORM_SUBMITTED, ChannelName: channel, FormName: formName),
            () => FormEventPayload.Build(item, formName, form?.FormDisplayName, channel),
            new WebhookEventSource(item.BizFormClassName, item.ItemID, null, formName),
            $"form:{formName}:{item.ItemID}");
    }

    private string? CurrentWebsiteChannel()
    {
        try
        {
            // Scoped service: resolve it from the current request.
            var requestServices = services.GetService<IHttpContextAccessor>()?.HttpContext?.RequestServices;
            string? name = requestServices?.GetService<IWebsiteChannelContext>()?.WebsiteChannelName;
            return string.IsNullOrEmpty(name) ? null : name;
        }
        catch (Exception)
        {
            // No request or no website channel (for example a form record created by code or the administration).
            return null;
        }
    }
}

/// <summary>
/// Data of <c>form.submitted</c>: the form, the record ID, and every field value of the record (no fields are removed;
/// use a transformer with <see cref="WebhookPayloadFilter"/> to remove or hash personal data).
/// </summary>
internal static class FormEventPayload
{
    public static Dictionary<string, object?> Build(BizFormItem item, string formName, string? formDisplayName, string? channel)
    {
        var fields = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (string column in item.ColumnNames)
        {
            object? value = item.GetValue(column);
            if (value is byte[])
            {
                continue;
            }

            fields[column] = value is DBNull ? null : value;
        }

        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["form"] = formName,
            ["formDisplayName"] = formDisplayName,
            ["itemId"] = item.ItemID,
            ["channel"] = channel,
            ["fields"] = fields,
        };
    }
}

/// <summary>
/// <c>workflow.step_changed</c> from <see cref="ContentItemWorkflowEvents"/> and <see cref="WebPageWorkflowEvents"/> MoveToStep.
/// Not raised when an item is published or enters the first Draft step (Xperience raises no MoveToStep event then).
/// </summary>
internal sealed class WorkflowEventSource(IWebhookEventDispatcher dispatcher, ContentItemLookup lookup)
{
    public void Register()
    {
        ContentItemWorkflowEvents.MoveToStep.Execute += (_, e) => OnContentItem(e);
        WebPageWorkflowEvents.MoveToStep.Execute += (_, e) => OnWebPage(e);
    }

    private void OnContentItem(ContentItemWorkflowMoveToStepArguments e)
    {
        if (!dispatcher.HasSubscribers(WebhookEventTypes.WORKFLOW_STEP_CHANGED))
        {
            return;
        }

        var (workspace, isReusable) = lookup.Get(e.ID);
        if (isReusable == false)
        {
            // Pages raise their own MoveToStep event.
            return;
        }

        Raise(e.ID, e.Guid, e.Name, e.DisplayName, e.ContentTypeName, e.ContentLanguageName, workspace, null, null, e.OriginalStepName, e.StepName, e.UserID, $"content:{e.Guid}");
    }

    private void OnWebPage(WebPageWorkflowMoveToStepArguments e)
    {
        if (!dispatcher.HasSubscribers(WebhookEventTypes.WORKFLOW_STEP_CHANGED))
        {
            return;
        }

        Raise(e.ID, e.Guid, e.Name, e.DisplayName, e.ContentTypeName, e.ContentLanguageName, null, e.WebsiteChannelName, e.TreePath, e.OriginalStepName, e.StepName, e.UserID, $"page:{e.Guid}");
    }

    private void Raise(int id, Guid guid, string name, string displayName, string contentType, string language, string? workspace, string? channel, string? treePath,
        string originalStep, string step, int userId, string orderingKey) =>
        dispatcher.Raise(
            new WebhookEventFacts(WebhookEventTypes.WORKFLOW_STEP_CHANGED, ContentTypeName: contentType, ChannelName: channel, WorkspaceName: workspace),
            () => ContentEventPayload.Build(id, guid, name, displayName, contentType, language, workspace, channel, treePath, new()
            {
                ["itemKind"] = channel is null ? "contentItem" : "page",
                ["originalStep"] = originalStep,
                ["step"] = step,
                ["userId"] = userId,
            }),
            new WebhookEventSource(contentType, id, guid, name),
            orderingKey);
}

/// <summary>
/// <see cref="IWebhookEventPublisher"/>: <c>custom.&lt;name&gt;</c> events raised by application code.
/// </summary>
internal sealed class WebhookEventPublisher(IWebhookEventDispatcher dispatcher) : IWebhookEventPublisher
{
    public Task PublishAsync(string customEventName, object data, string? orderingKey = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(data);

        string name = customEventName?.Trim() ?? string.Empty;
        if (name.StartsWith(WebhookEventTypes.CUSTOM_PREFIX, StringComparison.OrdinalIgnoreCase))
        {
            name = name[WebhookEventTypes.CUSTOM_PREFIX.Length..];
        }
        name = name.ToLowerInvariant();
        if (!WebhookEventTypes.IsValidCustomName(name))
        {
            throw new ArgumentException($"'{customEventName}' is not a valid custom event name: 1–100 lowercase letters, digits, '.', '-', or '_', starting with a letter or digit.", nameof(customEventName));
        }

        string eventType = WebhookEventTypes.CUSTOM_PREFIX + name;
        if (dispatcher.HasSubscribers(eventType))
        {
            dispatcher.Raise(new WebhookEventFacts(eventType), () => data, new WebhookEventSource(eventType), orderingKey);
        }

        return Task.CompletedTask;
    }
}
