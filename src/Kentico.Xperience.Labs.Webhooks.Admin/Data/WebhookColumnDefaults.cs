using System.Globalization;

using CMS.DataEngine;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Data;

/// <summary>
/// Fills unset columns before an insert through the API: the database default of each column, a new GUID for
/// required GUID columns, and the current time for <c>*CreatedWhen</c>. Xperience inserts NULL for unset columns,
/// so database defaults alone do not apply. Bulk inserts bypass this; set the values there.
/// </summary>
internal static class WebhookColumnDefaults
{
    internal static readonly (ObjectTypeInfo TypeInfo, WebhookColumn[] Columns)[] Types =
    [
        (IncomingWebhookInfo.TYPEINFO, WebhooksClassColumns.IncomingWebhook),
        (OutgoingWebhookInfo.TYPEINFO, WebhooksClassColumns.OutgoingWebhook),
        (DeliveryInfo.TYPEINFO, WebhooksClassColumns.Delivery),
        (CallLogInfo.TYPEINFO, WebhooksClassColumns.CallLog),
        (ChangeHistoryInfo.TYPEINFO, WebhooksClassColumns.ChangeHistory),
        (QueueMessageInfo.TYPEINFO, WebhooksClassColumns.QueueMessage),
    ];

    /// <summary>
    /// Subscribes to Insert.Before of the six types. Call once at module init.
    /// </summary>
    public static void Register(TimeProvider timeProvider)
    {
        foreach (var (typeInfo, columns) in Types)
        {
            typeInfo.Events.Insert.Before += (_, e) => Apply(e.Object, columns, timeProvider.GetLocalNow().DateTime);
        }
    }

    /// <summary>
    /// Sets unset (null) columns of <paramref name="info"/>.
    /// </summary>
    internal static void Apply(BaseInfo info, IEnumerable<WebhookColumn> columns, DateTime now)
    {
        foreach (var column in columns)
        {
            object? current = info.GetValue(column.Name);
            if (current is not null and not DBNull)
            {
                continue;
            }

            object? value = GetDefault(column, now);
            if (value is not null)
            {
                info.SetValue(column.Name, value);
            }
        }
    }

    internal static object? GetDefault(WebhookColumn column, DateTime now)
    {
        if (column.DefaultValue is { } text)
        {
            return column.DataType switch
            {
                FieldDataType.Boolean => bool.Parse(text),
                FieldDataType.Integer => int.Parse(text, CultureInfo.InvariantCulture),
                FieldDataType.LongInteger => long.Parse(text, CultureInfo.InvariantCulture),
                _ => text,
            };
        }

        if (!column.Required)
        {
            return null;
        }

        if (column.DataType == FieldDataType.Guid)
        {
            return Guid.NewGuid();
        }

        if (column.DataType == FieldDataType.DateTime && column.Name.EndsWith("CreatedWhen", StringComparison.Ordinal))
        {
            return now;
        }

        return null;
    }
}
