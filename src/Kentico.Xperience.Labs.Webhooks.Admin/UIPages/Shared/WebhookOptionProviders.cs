using CMS.ContentEngine;
using CMS.DataEngine;
using CMS.Membership;
using CMS.OnlineForms;
using CMS.Workspaces;

using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Admin.Base.Forms;
using Kentico.Xperience.Labs.Webhooks.Admin.Components;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Outgoing;

using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Admin.UIPages.Shared;

/// <summary>
/// Registered incoming processors (<see cref="IWebhookComponentRegistry"/>).
/// </summary>
internal sealed class IncomingProcessorOptionsProvider(IWebhookComponentRegistry registry) : IDropDownOptionsProvider
{
    public Task<IEnumerable<DropDownOptionItem>> GetOptionItems() =>
        Task.FromResult(registry.IncomingProcessors.Select(d => new DropDownOptionItem { Value = d.CodeName, Text = $"{d.DisplayName} ({d.CodeName})" }));
}

/// <summary>
/// Registered outgoing transformers (<see cref="IWebhookComponentRegistry"/>).
/// </summary>
internal sealed class OutgoingTransformerOptionsProvider(IWebhookComponentRegistry registry) : IDropDownOptionsProvider
{
    public Task<IEnumerable<DropDownOptionItem>> GetOptionItems() =>
        Task.FromResult(registry.OutgoingTransformers.Select(d => new DropDownOptionItem { Value = d.CodeName, Text = $"{d.DisplayName} ({d.CodeName})" }));
}

/// <summary>
/// Base for multi-select data providers over a small, fully loaded list of (value, text) pairs, searched in memory.
/// </summary>
internal abstract class InMemorySelectorDataProvider : IGeneralSelectorDataProvider
{
    private const int PAGE_SIZE = 50;

    protected abstract Task<IReadOnlyList<ObjectSelectorListItem<string>>> LoadItems(CancellationToken cancellationToken);

    public async Task<PagedSelectListItems<string>> GetItemsAsync(string searchTerm, int pageIndex, CancellationToken cancellationToken)
    {
        var items = await LoadItems(cancellationToken);
        var matching = string.IsNullOrWhiteSpace(searchTerm)
            ? items
            : [.. items.Where(i => i.Text.Contains(searchTerm, StringComparison.OrdinalIgnoreCase) || i.Value.Contains(searchTerm, StringComparison.OrdinalIgnoreCase))];

        return new PagedSelectListItems<string>
        {
            Items = matching.Skip(pageIndex * PAGE_SIZE).Take(PAGE_SIZE),
            NextPageAvailable = matching.Count > (pageIndex + 1) * PAGE_SIZE,
        };
    }

    public async Task<IEnumerable<ObjectSelectorListItem<string>>> GetSelectedItemsAsync(IEnumerable<string> selectedValues, CancellationToken cancellationToken)
    {
        var items = await LoadItems(cancellationToken);
        return (selectedValues ?? []).Select(value =>
            items.FirstOrDefault(i => string.Equals(i.Value, value, StringComparison.OrdinalIgnoreCase))
            ?? new ObjectSelectorListItem<string> { Value = value, Text = value, IsValid = false });
    }

    protected static ObjectSelectorListItem<string> Item(string value, string text) => new() { Value = value, Text = text, IsValid = true };
}

/// <summary>
/// Built-in event types (<see cref="WebhookEventTypes.BuiltIn"/>).
/// </summary>
internal sealed class EventTypeSelectorDataProvider : InMemorySelectorDataProvider
{
    protected override Task<IReadOnlyList<ObjectSelectorListItem<string>>> LoadItems(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ObjectSelectorListItem<string>>>([.. WebhookEventTypes.BuiltIn.Select(e => Item(e.Type, $"{e.DisplayName} ({e.Type})"))]);
}

/// <summary>
/// Content types (reusable, website, email, headless), by code name.
/// </summary>
internal sealed class ContentTypeSelectorDataProvider : InMemorySelectorDataProvider
{
    protected override async Task<IReadOnlyList<ObjectSelectorListItem<string>>> LoadItems(CancellationToken cancellationToken)
    {
        var classes = await DataClassInfoProvider.ProviderObject.Get()
            .WhereEquals(nameof(DataClassInfo.ClassType), ClassType.CONTENT_TYPE)
            .Columns(nameof(DataClassInfo.ClassName), nameof(DataClassInfo.ClassDisplayName))
            .OrderBy(nameof(DataClassInfo.ClassDisplayName))
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken);

        return [.. classes.Select(c => Item(c.ClassName, $"{c.ClassDisplayName} ({c.ClassName})"))];
    }
}

/// <summary>
/// Channels, by code name.
/// </summary>
internal sealed class ChannelSelectorDataProvider(IInfoProvider<ChannelInfo> channelProvider) : InMemorySelectorDataProvider
{
    protected override async Task<IReadOnlyList<ObjectSelectorListItem<string>>> LoadItems(CancellationToken cancellationToken)
    {
        var channels = await channelProvider.Get()
            .OrderBy(nameof(ChannelInfo.ChannelDisplayName))
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken);

        return [.. channels.Select(c => Item(c.ChannelName, $"{c.ChannelDisplayName} ({c.ChannelType})"))];
    }
}

/// <summary>
/// Workspaces, by code name.
/// </summary>
internal sealed class WorkspaceSelectorDataProvider(IInfoProvider<WorkspaceInfo> workspaceProvider) : InMemorySelectorDataProvider
{
    protected override async Task<IReadOnlyList<ObjectSelectorListItem<string>>> LoadItems(CancellationToken cancellationToken)
    {
        var workspaces = await workspaceProvider.Get()
            .OrderBy(nameof(WorkspaceInfo.WorkspaceDisplayName))
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken);

        return [.. workspaces.Select(w => Item(w.WorkspaceName, w.WorkspaceDisplayName))];
    }
}

/// <summary>
/// Object types allowed by <see cref="KenticoLabsWebhooksOptions.AllowedObjectTypes"/>.
/// </summary>
internal sealed class ObjectTypeSelectorDataProvider(IOptions<KenticoLabsWebhooksOptions> options) : InMemorySelectorDataProvider
{
    protected override Task<IReadOnlyList<ObjectSelectorListItem<string>>> LoadItems(CancellationToken cancellationToken)
    {
        IEnumerable<string> allowed = options.Value.AllowedObjectTypes ?? [.. KenticoLabsWebhooksOptions.DefaultAllowedObjectTypes];
        return Task.FromResult<IReadOnlyList<ObjectSelectorListItem<string>>>([.. allowed.Select(t => Item(t, t))]);
    }
}

/// <summary>
/// Forms, by code name.
/// </summary>
internal sealed class FormSelectorDataProvider(IInfoProvider<BizFormInfo> formProvider) : InMemorySelectorDataProvider
{
    protected override async Task<IReadOnlyList<ObjectSelectorListItem<string>>> LoadItems(CancellationToken cancellationToken)
    {
        var forms = await formProvider.Get()
            .OrderBy(nameof(BizFormInfo.FormDisplayName))
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken);

        return [.. forms.Select(f => Item(f.FormName, $"{f.FormDisplayName} ({f.FormName})"))];
    }
}

/// <summary>
/// Enabled administration users, by GUID (portable across environments).
/// </summary>
internal sealed class UserSelectorDataProvider(IInfoProvider<UserInfo> userProvider) : InMemorySelectorDataProvider
{
    protected override async Task<IReadOnlyList<ObjectSelectorListItem<string>>> LoadItems(CancellationToken cancellationToken)
    {
        var users = await userProvider.Get()
            .WhereTrue(nameof(UserInfo.UserEnabled))
            .WhereTrue(nameof(UserInfo.UserAdministrationAccess))
            .OrderBy(nameof(UserInfo.UserName))
            .GetEnumerableTypedResultAsync(cancellationToken: cancellationToken);

        return [.. users.Select(u => Item(u.UserGUID.ToString(), string.IsNullOrWhiteSpace(u.FullName) ? u.UserName : $"{u.FullName} ({u.UserName})"))];
    }
}

/// <summary>
/// Converts between the stored JSON array columns and selector values.
/// </summary>
internal static class SelectorValues
{
    public static IEnumerable<string> FromJson(string? json) => WebhookCodeNameList.Parse(json);

    public static string ToJson(IEnumerable<string>? values) => WebhookCodeNameList.Serialize(values);
}
