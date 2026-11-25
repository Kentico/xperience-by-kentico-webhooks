using System.Text.RegularExpressions;

using CMS.DataEngine;
using CMS.Helpers;

using Kentico.Xperience.Labs.Webhooks.Admin.Logging;

using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Outgoing.Events;

/// <summary>
/// <c>object.created</c>, <c>object.updated</c>, <c>object.deleted</c> for the allowed object types
/// (<see cref="KenticoLabsWebhooksOptions.AllowedObjectTypes"/>), from the global object events.
/// </summary>
internal sealed class ObjectEventSource(
    IWebhookEventDispatcher dispatcher,
    IOptionsMonitor<KenticoLabsWebhooksOptions> options)
{
    public void Register()
    {
        ObjectEvents.Insert.After += (_, e) => Raise(WebhookEventTypes.OBJECT_CREATED, e.Object, null);
        // Changed columns are known only before the update; the event is raised once the update has finished.
        ObjectEvents.Update.Before += (_, e) =>
        {
            var info = e.Object;
            if (!IsCandidate(WebhookEventTypes.OBJECT_UPDATED, info))
            {
                return;
            }

            var changed = info.ColumnNames.Where(info.ItemChanged).ToList();
            e.CallWhenFinished(() => Raise(WebhookEventTypes.OBJECT_UPDATED, info, changed));
        };
        ObjectEvents.Delete.After += (_, e) => Raise(WebhookEventTypes.OBJECT_DELETED, e.Object, null);
    }

    private bool IsCandidate(string eventType, BaseInfo? info)
    {
        if (info is null)
        {
            return false;
        }

        string objectType = info.TypeInfo.ObjectType;
        var allowed = (IEnumerable<string>?)options.CurrentValue.AllowedObjectTypes ?? KenticoLabsWebhooksOptions.DefaultAllowedObjectTypes;
        if (!allowed.Contains(objectType, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        // The library's own event log entries would loop (a failed send logs an entry, which raises an event ...).
        if (string.Equals(objectType, "cms.eventlog", StringComparison.OrdinalIgnoreCase)
            && string.Equals(ValidationHelper.GetString(info.GetValue("Source"), string.Empty), WebhooksEventLogger.SOURCE, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return dispatcher.HasSubscribers(eventType);
    }

    private void Raise(string eventType, BaseInfo? info, IReadOnlyList<string>? changedColumns)
    {
        if (info is null || (changedColumns is null && !IsCandidate(eventType, info)))
        {
            return;
        }

        var typeInfo = info.TypeInfo;
        int id = info.Generalized.ObjectID;
        var guid = info.Generalized.ObjectGUID;
        string? codeName = Text(info.Generalized.ObjectCodeName);
        string? displayName = Text(info.Generalized.ObjectDisplayName);
        string key = guid != Guid.Empty ? $"{typeInfo.ObjectType}:{guid}" : $"{typeInfo.ObjectType}:{id}";

        dispatcher.Raise(
            new WebhookEventFacts(eventType, ObjectType: typeInfo.ObjectType),
            () => ObjectEventPayload.Build(info, changedColumns),
            new WebhookEventSource(typeInfo.ObjectType, id, guid == Guid.Empty ? null : guid, codeName ?? displayName),
            key);
    }

    private static string? Text(string? value) => string.IsNullOrEmpty(value) ? null : value;
}

/// <summary>
/// Data of object events (pure apart from reading the object): object type, ID, GUID, names, changed columns on update,
/// and the object's fields without binary, sensitive, or secret-looking columns.
/// </summary>
internal static partial class ObjectEventPayload
{
    public static Dictionary<string, object?> Build(BaseInfo info, IReadOnlyList<string>? changedColumns)
    {
        var typeInfo = info.TypeInfo;
        var excluded = new HashSet<string>(typeInfo.SensitiveColumns ?? [], StringComparer.OrdinalIgnoreCase);

        var fields = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (string column in info.ColumnNames)
        {
            object? value = info.GetValue(column);
            if (IsAllowedField(column, value, excluded))
            {
                fields[column] = value is DBNull ? null : value;
            }
        }

        var data = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["objectType"] = typeInfo.ObjectType,
            ["id"] = info.Generalized.ObjectID,
            ["guid"] = info.Generalized.ObjectGUID == Guid.Empty ? null : info.Generalized.ObjectGUID,
            ["codeName"] = string.IsNullOrEmpty(info.Generalized.ObjectCodeName) ? null : info.Generalized.ObjectCodeName,
            ["displayName"] = string.IsNullOrEmpty(info.Generalized.ObjectDisplayName) ? null : info.Generalized.ObjectDisplayName,
        };
        if (changedColumns is not null)
        {
            data["changedColumns"] = changedColumns.Where(c => IsAllowedField(c, null, excluded)).ToList();
        }
        data["fields"] = fields;

        return data;
    }

    /// <summary>
    /// Whether a column may leave Xperience: not sensitive, not binary, and not named like a secret.
    /// </summary>
    public static bool IsAllowedField(string column, object? value, IReadOnlySet<string> sensitiveColumns) =>
        !sensitiveColumns.Contains(column) && value is not byte[] && !SecretNameRegex().IsMatch(column);

    [GeneratedRegex("password|secret|salt|hash|token|apikey|credential", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SecretNameRegex();
}
