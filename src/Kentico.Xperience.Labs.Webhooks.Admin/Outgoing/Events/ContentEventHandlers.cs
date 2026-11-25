using CMS.Base;
using CMS.ContentEngine;
using CMS.ContentEngine.Internal;
using CMS.DataEngine;
using CMS.Websites;
using CMS.Workspaces;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Outgoing.Events;

/// <summary>
/// Looks up content item metadata the content events do not carry (workspace), only after a webhook subscribes to the event.
/// </summary>
internal sealed class ContentItemLookup(IInfoProvider<ContentItemInfo> contentItems, IInfoProvider<WorkspaceInfo> workspaces)
{
    public (string? WorkspaceName, bool? IsReusable) Get(int contentItemId)
    {
        var item = contentItems.Get(contentItemId);
        if (item is null)
        {
            return (null, null);
        }

        string? workspace = item.ContentItemWorkspaceID > 0 ? workspaces.Get(item.ContentItemWorkspaceID)?.WorkspaceName : null;

        return (workspace, item.ContentItemIsReusable);
    }
}

/// <summary>
/// <c>content.published</c>, <c>content.unpublished</c>, <c>content.deleted</c> for reusable content items.
/// </summary>
internal sealed class ContentItemEventHandlers(IWebhookEventDispatcher dispatcher, ContentItemLookup lookup) :
    IAsyncEventHandler<AfterPublishContentItemEvent>,
    IAsyncEventHandler<AfterUnpublishContentItemEvent>,
    IAsyncEventHandler<AfterDeleteContentItemEvent>
{
    public Task HandleAsync(AfterPublishContentItemEvent asyncEvent, CancellationToken cancellationToken)
    {
        var d = asyncEvent.Data;
        Raise(WebhookEventTypes.CONTENT_PUBLISHED, d.ID, d.Guid, d.Name, d.DisplayName, d.ContentTypeName, d.ContentLanguageName, new() { ["isFirstTimePublished"] = d.IsFirstTimePublished });
        return Task.CompletedTask;
    }

    public Task HandleAsync(AfterUnpublishContentItemEvent asyncEvent, CancellationToken cancellationToken)
    {
        var d = asyncEvent.Data;
        Raise(WebhookEventTypes.CONTENT_UNPUBLISHED, d.ID, d.Guid, d.Name, d.DisplayName, d.ContentTypeName, d.ContentLanguageName, []);
        return Task.CompletedTask;
    }

    public Task HandleAsync(AfterDeleteContentItemEvent asyncEvent, CancellationToken cancellationToken)
    {
        var d = asyncEvent.Data;
        Raise(WebhookEventTypes.CONTENT_DELETED, d.ID, d.Guid, d.Name, d.DisplayName, d.ContentTypeName, d.ContentLanguageName, new() { ["isCompletelyRemoved"] = d.IsCompletelyRemoved });
        return Task.CompletedTask;
    }

    private void Raise(string eventType, int id, Guid guid, string name, string displayName, string contentType, string language, Dictionary<string, object?> extra)
    {
        if (!dispatcher.HasSubscribers(eventType))
        {
            return;
        }

        // Deleted items may be gone already; the workspace is then unknown.
        var (workspace, isReusable) = lookup.Get(id);
        if (isReusable == false)
        {
            // Web pages are content items too; they raise page.* events.
            return;
        }

        dispatcher.Raise(
            new WebhookEventFacts(eventType, ContentTypeName: contentType, WorkspaceName: workspace),
            () => ContentEventPayload.Build(id, guid, name, displayName, contentType, language, workspace, null, null, extra),
            new WebhookEventSource(contentType, id, guid, name),
            $"content:{guid}");
    }
}

/// <summary>
/// <c>page.published</c>, <c>page.unpublished</c>, <c>page.deleted</c> for website channel pages.
/// </summary>
internal sealed class WebPageEventHandlers(IWebhookEventDispatcher dispatcher) :
    IAsyncEventHandler<AfterPublishWebPageEvent>,
    IAsyncEventHandler<AfterUnpublishWebPageEvent>,
    IAsyncEventHandler<AfterDeleteWebPageEvent>
{
    public Task HandleAsync(AfterPublishWebPageEvent asyncEvent, CancellationToken cancellationToken)
    {
        var d = asyncEvent.Data;
        Raise(WebhookEventTypes.PAGE_PUBLISHED, d.ID, d.Guid, d.Name, d.DisplayName, d.ContentTypeName, d.ContentLanguageName, d.WebsiteChannelName, d.TreePath, new() { ["isFirstTimePublished"] = d.IsFirstTimePublished });
        return Task.CompletedTask;
    }

    public Task HandleAsync(AfterUnpublishWebPageEvent asyncEvent, CancellationToken cancellationToken)
    {
        var d = asyncEvent.Data;
        Raise(WebhookEventTypes.PAGE_UNPUBLISHED, d.ID, d.Guid, d.Name, d.DisplayName, d.ContentTypeName, d.ContentLanguageName, d.WebsiteChannelName, d.TreePath, []);
        return Task.CompletedTask;
    }

    public Task HandleAsync(AfterDeleteWebPageEvent asyncEvent, CancellationToken cancellationToken)
    {
        var d = asyncEvent.Data;
        Raise(WebhookEventTypes.PAGE_DELETED, d.ID, d.Guid, d.Name, d.DisplayName, d.ContentTypeName, d.ContentLanguageName, d.WebsiteChannelName, d.TreePath, new() { ["isCompletelyRemoved"] = d.IsCompletelyRemoved });
        return Task.CompletedTask;
    }

    private void Raise(string eventType, int id, Guid guid, string name, string displayName, string contentType, string language, string channel, string treePath, Dictionary<string, object?> extra)
    {
        if (!dispatcher.HasSubscribers(eventType))
        {
            return;
        }

        dispatcher.Raise(
            new WebhookEventFacts(eventType, ContentTypeName: contentType, ChannelName: channel),
            () => ContentEventPayload.Build(id, guid, name, displayName, contentType, language, null, channel, treePath, extra),
            new WebhookEventSource(contentType, id, guid, name),
            $"page:{guid}");
    }
}

/// <summary>
/// Data of content, page, and workflow events.
/// </summary>
internal static class ContentEventPayload
{
    public static Dictionary<string, object?> Build(
        int id, Guid guid, string name, string displayName, string contentType, string language,
        string? workspace, string? channel, string? treePath, Dictionary<string, object?> extra)
    {
        var data = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["id"] = id,
            ["guid"] = guid,
            ["name"] = name,
            ["displayName"] = displayName,
            ["contentType"] = contentType,
            ["language"] = language,
        };
        if (workspace is not null)
        {
            data["workspace"] = workspace;
        }
        if (channel is not null)
        {
            data["channel"] = channel;
        }
        if (treePath is not null)
        {
            data["treePath"] = treePath;
        }
        foreach (var (key, value) in extra)
        {
            data[key] = value;
        }

        return data;
    }
}
