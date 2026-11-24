using CMS.DataEngine;
using CMS.Helpers;
using CMS.Membership;

using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Logging;

namespace Kentico.Xperience.Labs.Webhooks.Admin.ChangeHistory;

/// <summary>
/// The user a change is recorded for.
/// </summary>
/// <param name="UserId">User ID, 0 for system or API changes.</param>
/// <param name="UserName">User name, or <see cref="SYSTEM_USER_NAME"/>.</param>
internal readonly record struct WebhookChangeUser(int UserId, string UserName)
{
    public const string SYSTEM_USER_NAME = "system";

    public static WebhookChangeUser System => new(0, SYSTEM_USER_NAME);
}

/// <summary>
/// Returns the user making the current change.
/// </summary>
internal interface IWebhookChangeUserAccessor
{
    public WebhookChangeUser GetCurrentUser();
}

/// <summary>
/// Current user from <see cref="MembershipContext.AuthenticatedUser"/>; system when none or public.
/// </summary>
internal sealed class MembershipWebhookChangeUserAccessor : IWebhookChangeUserAccessor
{
    public WebhookChangeUser GetCurrentUser()
    {
        var user = MembershipContext.AuthenticatedUser;

        return user is null || user.UserID <= 0 || user.IsPublic()
            ? WebhookChangeUser.System
            : new WebhookChangeUser(user.UserID, user.UserName);
    }
}

/// <summary>
/// Writes change history rows from object events of both webhook types, so changes made through the API are recorded too.
/// Also stamps the created/modified columns.
/// </summary>
internal sealed class WebhookChangeHistoryRecorder(
    IInfoProvider<ChangeHistoryInfo> historyProvider,
    IWebhookChangeUserAccessor userAccessor,
    IWebhooksEventLogger logger,
    TimeProvider timeProvider)
{
    internal static readonly WebhookTypeColumns Incoming = new(
        WebhookKind.Incoming,
        nameof(IncomingWebhookInfo.IncomingWebhookID),
        nameof(IncomingWebhookInfo.IncomingWebhookGUID),
        nameof(IncomingWebhookInfo.IncomingWebhookName),
        nameof(IncomingWebhookInfo.IncomingWebhookEnabled),
        nameof(IncomingWebhookInfo.IncomingWebhookCreatedWhen),
        nameof(IncomingWebhookInfo.IncomingWebhookCreatedByUserID),
        nameof(IncomingWebhookInfo.IncomingWebhookLastModifiedByUserID),
        IncomingWebhookInfo.SecretColumns,
        [nameof(IncomingWebhookInfo.IncomingWebhookID), .. IncomingWebhookInfo.RuntimeStateColumns]);

    internal static readonly WebhookTypeColumns Outgoing = new(
        WebhookKind.Outgoing,
        nameof(OutgoingWebhookInfo.OutgoingWebhookID),
        nameof(OutgoingWebhookInfo.OutgoingWebhookGUID),
        nameof(OutgoingWebhookInfo.OutgoingWebhookName),
        nameof(OutgoingWebhookInfo.OutgoingWebhookEnabled),
        nameof(OutgoingWebhookInfo.OutgoingWebhookCreatedWhen),
        nameof(OutgoingWebhookInfo.OutgoingWebhookCreatedByUserID),
        nameof(OutgoingWebhookInfo.OutgoingWebhookLastModifiedByUserID),
        OutgoingWebhookInfo.SecretColumns,
        [nameof(OutgoingWebhookInfo.OutgoingWebhookID), .. OutgoingWebhookInfo.RuntimeStateColumns]);

    /// <summary>
    /// Subscribes to the object events. Call once at module init.
    /// </summary>
    public void Register()
    {
        Register(IncomingWebhookInfo.TYPEINFO, Incoming);
        Register(OutgoingWebhookInfo.TYPEINFO, Outgoing);
    }

    private void Register(ObjectTypeInfo typeInfo, WebhookTypeColumns columns)
    {
        typeInfo.Events.Insert.Before += (_, e) => StampInsert(e.Object, columns);
        typeInfo.Events.Insert.After += (_, e) => RecordInsert(e.Object, columns);
        typeInfo.Events.Update.Before += (_, e) => RecordUpdate(e, columns);
        typeInfo.Events.Delete.After += (_, e) => RecordDelete(e.Object, columns);
    }

    private void StampInsert(BaseInfo info, WebhookTypeColumns columns)
    {
        var user = userAccessor.GetCurrentUser();
        if (ValidationHelper.GetDateTime(info.GetValue(columns.CreatedWhen), DateTimeHelper.ZERO_TIME) == DateTimeHelper.ZERO_TIME)
        {
            info.SetValue(columns.CreatedWhen, timeProvider.GetLocalNow().DateTime);
        }
        if (user.UserId > 0)
        {
            if (ValidationHelper.GetInteger(info.GetValue(columns.CreatedByUserId), 0) == 0)
            {
                info.SetValue(columns.CreatedByUserId, user.UserId);
            }
            info.SetValue(columns.LastModifiedByUserId, user.UserId);
        }
    }

    private void RecordInsert(BaseInfo info, WebhookTypeColumns columns)
    {
        var changes = WebhookChangeDiffBuilder.Build(
            new Dictionary<string, object?>(),
            Snapshot(info),
            columns.SecretColumns,
            [.. columns.IgnoredColumns, columns.CreatedWhen, columns.CreatedByUserId]);

        Write(info, columns, WebhookChangeAction.Created, changes, userAccessor.GetCurrentUser());
    }

    private void RecordUpdate(ObjectEventArgs e, WebhookTypeColumns columns)
    {
        var info = e.Object;
        var before = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        var after = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (string column in info.ColumnNames.Where(info.ItemChanged))
        {
            before[column] = info.GetOriginalValue(column);
            after[column] = info.GetValue(column);
        }

        var changes = WebhookChangeDiffBuilder.Build(before, after, columns.SecretColumns, columns.IgnoredColumns);
        var action = WebhookChangeDiffBuilder.ResolveUpdateAction(changes, columns.Enabled);
        if (action is null)
        {
            // Runtime state only (last call, status, counters): not an administrator change.
            return;
        }

        var user = userAccessor.GetCurrentUser();
        if (user.UserId > 0)
        {
            info.SetValue(columns.LastModifiedByUserId, user.UserId);
        }

        e.CallWhenFinished(() => Write(info, columns, action.Value, changes, user));
    }

    private void RecordDelete(BaseInfo info, WebhookTypeColumns columns) =>
        Write(info, columns, WebhookChangeAction.Deleted, [], userAccessor.GetCurrentUser());

    private void Write(BaseInfo info, WebhookTypeColumns columns, WebhookChangeAction action, IReadOnlyList<WebhookFieldChange> changes, WebhookChangeUser user)
    {
        string name = ValidationHelper.GetString(info.GetValue(columns.Name), string.Empty);
        try
        {
            historyProvider.Set(new ChangeHistoryInfo
            {
                ChangeHistoryGUID = Guid.NewGuid(),
                ChangeHistoryWebhookType = columns.Kind.ToString(),
                ChangeHistoryWebhookID = ValidationHelper.GetInteger(info.GetValue(columns.Id), 0),
                ChangeHistoryWebhookGUID = ValidationHelper.GetGuid(info.GetValue(columns.Guid), Guid.Empty),
                ChangeHistoryWebhookName = name,
                ChangeHistoryUserID = user.UserId,
                ChangeHistoryUserName = user.UserName,
                ChangeHistoryAction = action.ToString(),
                ChangeHistoryChangesJson = changes.Count == 0 ? string.Empty : WebhookChangeDiffBuilder.ToJson(changes),
                ChangeHistoryCreatedWhen = timeProvider.GetLocalNow().DateTime,
            });
        }
        catch (Exception ex)
        {
            logger.LogException("CHANGE_HISTORY_FAILED", ex, $"Could not record '{action}' for {columns.Kind} webhook '{name}'.");
        }

        if (action is WebhookChangeAction.SecretRotated or WebhookChangeAction.Deleted)
        {
            string verb = action == WebhookChangeAction.Deleted ? "deleted" : "had a secret changed";
            logger.LogInformation(
                action == WebhookChangeAction.Deleted ? "WEBHOOK_DELETED" : "WEBHOOK_SECRET_CHANGED",
                $"{columns.Kind} webhook '{name}' {verb} by {user.UserName}.");
        }
    }

    private static Dictionary<string, object?> Snapshot(BaseInfo info)
    {
        var values = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (string column in info.ColumnNames)
        {
            values[column] = info.GetValue(column);
        }

        return values;
    }

    internal sealed record WebhookTypeColumns(
        WebhookKind Kind,
        string Id,
        string Guid,
        string Name,
        string Enabled,
        string CreatedWhen,
        string CreatedByUserId,
        string LastModifiedByUserId,
        IReadOnlyList<string> SecretColumns,
        IReadOnlyList<string> IgnoredColumns);
}
