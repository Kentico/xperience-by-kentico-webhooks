using System.Data;

using CMS.DataEngine;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Data;

/// <summary>
/// Direct SQL against the webhook tables, for runtime state and high-volume rows (deliveries, queue messages, counters)
/// where <see cref="IInfoProvider{TInfo}"/> would add per-row overhead, CI/CD writes, or change history.
/// </summary>
internal static class WebhookSql
{
    public const string OUTGOING_WEBHOOK_TABLE = "KenticoLabsWebhooks_OutgoingWebhook";
    public const string DELIVERY_TABLE = "KenticoLabsWebhooks_Delivery";
    public const string QUEUE_MESSAGE_TABLE = "KenticoLabsWebhooks_QueueMessage";

    // SQL Server allows 2100 parameters per command; chunks of multi-row statements stay below that.
    public const int MAX_PARAMETERS = 2000;

    public static DataTable Query(string sql, IEnumerable<KeyValuePair<string, object?>> parameters)
    {
        var data = ConnectionHelper.ExecuteQuery(sql, ToParameters(parameters), QueryTypeEnum.SQLQuery);

        return data is { Tables.Count: > 0 } ? data.Tables[0] : new DataTable();
    }

    public static int Execute(string sql, IEnumerable<KeyValuePair<string, object?>> parameters) =>
        ConnectionHelper.ExecuteNonQuery(sql, ToParameters(parameters), QueryTypeEnum.SQLQuery);

    public static Task<int> ExecuteAsync(string sql, IEnumerable<KeyValuePair<string, object?>> parameters, CancellationToken cancellationToken) =>
        ConnectionHelper.ExecuteNonQueryAsync(sql, ToParameters(parameters), QueryTypeEnum.SQLQuery, cancellationToken);

    public static QueryDataParameters ToParameters(IEnumerable<KeyValuePair<string, object?>> parameters)
    {
        var result = new QueryDataParameters();
        foreach (var (name, value) in parameters)
        {
            result.Add(name, value ?? DBNull.Value);
        }

        return result;
    }

    public static int GetInt(DataRow row, string column) => row[column] is DBNull ? 0 : Convert.ToInt32(row[column], System.Globalization.CultureInfo.InvariantCulture);

    public static long GetLong(DataRow row, string column) => row[column] is DBNull ? 0 : Convert.ToInt64(row[column], System.Globalization.CultureInfo.InvariantCulture);

    public static string? GetString(DataRow row, string column) => row[column] is DBNull ? null : (string)row[column];

    public static DateTime? GetDateTime(DataRow row, string column) => row[column] is DBNull ? null : (DateTime)row[column];

    public static bool GetBool(DataRow row, string column) => row[column] is not DBNull && (bool)row[column];
}

/// <summary>
/// Named SQL parameters.
/// </summary>
internal sealed class SqlParameters : List<KeyValuePair<string, object?>>
{
    public SqlParameters Set(string name, object? value)
    {
        Add(new(name, value));
        return this;
    }
}
