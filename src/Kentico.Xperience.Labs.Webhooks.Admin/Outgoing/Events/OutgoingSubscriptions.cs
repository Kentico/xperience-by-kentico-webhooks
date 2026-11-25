using CMS.DataEngine;
using CMS.Helpers;

using Kentico.Xperience.Labs.Webhooks.Admin.Data;

using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Outgoing.Events;

/// <summary>
/// What a filter can check about an event. Unknown values are <see langword="null"/>.
/// </summary>
/// <param name="EventType">Event type, for example <c>page.published</c>.</param>
/// <param name="ContentTypeName">Content type code name (content, page, and workflow events).</param>
/// <param name="ChannelName">Channel code name (pages, page workflow, forms submitted on a website channel).</param>
/// <param name="WorkspaceName">Workspace code name (reusable content items).</param>
/// <param name="ObjectType">Object type (object events).</param>
/// <param name="FormName">Form code name (form events).</param>
internal sealed record WebhookEventFacts(
    string EventType,
    string? ContentTypeName = null,
    string? ChannelName = null,
    string? WorkspaceName = null,
    string? ObjectType = null,
    string? FormName = null);

/// <summary>
/// An active outgoing webhook with parsed filters. Empty filter sets match everything.
/// </summary>
internal sealed record OutgoingSubscription(
    int WebhookId,
    Guid WebhookGuid,
    string CodeName,
    IReadOnlySet<string> EventTypes,
    IReadOnlySet<string> ContentTypes,
    IReadOnlySet<string> Channels,
    IReadOnlySet<string> Workspaces,
    IReadOnlySet<string> ObjectTypes,
    IReadOnlySet<string> Forms,
    WebhookOrderingMode OrderingMode)
{
    public static OutgoingSubscription FromInfo(OutgoingWebhookInfo info, IEnumerable<string> allowedObjectTypes)
    {
        ArgumentNullException.ThrowIfNull(info);

        var allowed = new HashSet<string>(allowedObjectTypes, StringComparer.OrdinalIgnoreCase);
        var objectTypes = Set(WebhookCodeNameList.Parse(info.OutgoingWebhookObjectTypes));

        return new OutgoingSubscription(
            info.OutgoingWebhookID,
            info.OutgoingWebhookGUID,
            info.OutgoingWebhookCodeName,
            Set(WebhookCodeNameList.Parse(info.OutgoingWebhookEventTypes)),
            Set(WebhookCodeNameList.Parse(info.OutgoingWebhookContentTypes)),
            Set(WebhookCodeNameList.Parse(info.OutgoingWebhookChannels)),
            Set(WebhookCodeNameList.Parse(info.OutgoingWebhookWorkspaces)),
            // Only allowed object types; an empty selection means every allowed type.
            objectTypes.Count == 0 ? allowed : Set(objectTypes.Where(allowed.Contains)),
            Set(WebhookCodeNameList.Parse(info.OutgoingWebhookForms)),
            Enum.TryParse<WebhookOrderingMode>(info.OutgoingWebhookOrderingMode, true, out var mode) ? mode : WebhookOrderingMode.StrictPerWebhook);
    }

    public static IReadOnlySet<string> Set(IEnumerable<string> values) =>
        new HashSet<string>(values, StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Filter rules (pure).
/// </summary>
internal static class OutgoingSubscriptionMatcher
{
    /// <summary>
    /// Whether the subscription takes the event: it subscribes to the event type and every filter that applies to the
    /// event's category accepts it. A filter on a value the event does not know (for example a channel filter on a form
    /// submitted outside a website channel) does not match.
    /// </summary>
    public static bool Matches(OutgoingSubscription subscription, WebhookEventFacts facts)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        ArgumentNullException.ThrowIfNull(facts);

        if (!subscription.EventTypes.Contains(facts.EventType))
        {
            return false;
        }

        string type = facts.EventType;
        if (type.StartsWith("object.", StringComparison.Ordinal))
        {
            // ObjectTypes always holds the allowed types (empty selection = all allowed).
            return facts.ObjectType is not null && subscription.ObjectTypes.Contains(facts.ObjectType);
        }
        if (type.StartsWith("content.", StringComparison.Ordinal))
        {
            return Accepts(subscription.ContentTypes, facts.ContentTypeName) && Accepts(subscription.Workspaces, facts.WorkspaceName);
        }
        if (type.StartsWith("page.", StringComparison.Ordinal))
        {
            return Accepts(subscription.ContentTypes, facts.ContentTypeName) && Accepts(subscription.Channels, facts.ChannelName);
        }
        if (type.StartsWith("form.", StringComparison.Ordinal))
        {
            return Accepts(subscription.Forms, facts.FormName) && Accepts(subscription.Channels, facts.ChannelName);
        }
        if (type.StartsWith("workflow.", StringComparison.Ordinal))
        {
            // Pages are filtered by channel, reusable content items by workspace.
            return Accepts(subscription.ContentTypes, facts.ContentTypeName)
                && (facts.ChannelName is not null
                    ? Accepts(subscription.Channels, facts.ChannelName)
                    : Accepts(subscription.Workspaces, facts.WorkspaceName));
        }

        // custom.*: no filters.
        return true;
    }

    private static bool Accepts(IReadOnlySet<string> filter, string? value) =>
        filter.Count == 0 || (value is not null && filter.Contains(value));
}

/// <summary>
/// Active subscriptions indexed by event type.
/// </summary>
internal sealed class OutgoingSubscriptionSet
{
    public static readonly OutgoingSubscriptionSet Empty = new([]);

    private readonly Dictionary<string, OutgoingSubscription[]> byEventType;

    public OutgoingSubscriptionSet(IEnumerable<OutgoingSubscription> subscriptions)
    {
        All = [.. subscriptions];
        byEventType = All
            .SelectMany(s => s.EventTypes.Select(e => (EventType: e, Subscription: s)))
            .GroupBy(x => x.EventType, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Subscription).ToArray(), StringComparer.OrdinalIgnoreCase);
        ObjectTypes = new HashSet<string>(All.SelectMany(s => s.ObjectTypes), StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<OutgoingSubscription> All { get; }

    /// <summary>
    /// Object types any subscription takes object events for.
    /// </summary>
    public IReadOnlySet<string> ObjectTypes { get; }

    /// <summary>
    /// Whether any subscription takes this event type (cheap first check before collecting event data).
    /// </summary>
    public bool HasSubscribers(string eventType) => byEventType.ContainsKey(eventType);

    public IReadOnlyList<OutgoingSubscription> Match(WebhookEventFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);

        if (!byEventType.TryGetValue(facts.EventType, out var candidates))
        {
            return [];
        }

        return [.. candidates.Where(s => OutgoingSubscriptionMatcher.Matches(s, facts))];
    }
}

/// <summary>
/// Cached active outgoing subscriptions.
/// </summary>
internal interface IOutgoingSubscriptionCache
{
    public OutgoingSubscriptionSet Get();
}

/// <summary>
/// Enabled outgoing webhooks of this environment (Blocked ones included: their events are held, not lost), cached with a
/// dependency on every outgoing webhook object, so a change on any instance clears it.
/// </summary>
internal sealed class OutgoingSubscriptionCache(
    IInfoProvider<OutgoingWebhookInfo> provider,
    IProgressiveCache cache,
    IOptionsMonitor<KenticoLabsWebhooksOptions> options) : IOutgoingSubscriptionCache
{
    private const int CACHE_MINUTES = 10;

    public OutgoingSubscriptionSet Get() =>
        cache.Load(
            settings =>
            {
                settings.CacheDependency = CacheHelper.GetCacheDependency($"{OutgoingWebhookInfo.OBJECT_TYPE}|all");
                return Load();
            },
            new CacheSettings(CACHE_MINUTES, nameof(OutgoingSubscriptionCache), options.CurrentValue.EnvironmentName));

    private OutgoingSubscriptionSet Load()
    {
        var current = options.CurrentValue;
        var allowed = current.AllowedObjectTypes ?? [.. KenticoLabsWebhooksOptions.DefaultAllowedObjectTypes];

        var webhooks = provider.Get()
            .WhereTrue(nameof(OutgoingWebhookInfo.OutgoingWebhookEnabled))
            .WhereEquals(nameof(OutgoingWebhookInfo.OutgoingWebhookEnabledEnvironment), current.EnvironmentName)
            .GetEnumerableTypedResult();

        return new OutgoingSubscriptionSet(webhooks.Select(w => OutgoingSubscription.FromInfo(w, allowed)));
    }
}
