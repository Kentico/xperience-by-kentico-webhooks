using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

using Kentico.Xperience.Labs.Webhooks.Admin.Data;

namespace Kentico.Xperience.Labs.Webhooks.Admin.ChangeHistory;

/// <summary>
/// One field change in the change history. Secret fields carry only <see cref="WebhookChangeDiffBuilder.SECRET_SET"/>
/// or <see langword="null"/>, never the value.
/// </summary>
/// <param name="Field">Column name.</param>
/// <param name="Before">Value before the change, or <see langword="null"/>.</param>
/// <param name="After">Value after the change, or <see langword="null"/>.</param>
/// <param name="Secret">Whether the field holds a secret.</param>
public sealed record WebhookFieldChange(
    [property: JsonPropertyName("field")] string Field,
    [property: JsonPropertyName("before")] string? Before,
    [property: JsonPropertyName("after")] string? After,
    [property: JsonPropertyName("secret"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Secret = false);

/// <summary>
/// Builds field-level diffs for the change history. Pure functions over column/value maps.
/// </summary>
public static class WebhookChangeDiffBuilder
{
    /// <summary>
    /// Shown instead of a secret value that is set.
    /// </summary>
    public const string SECRET_SET = "(set)";

    private static readonly JsonSerializerOptions jsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>
    /// Compares two column/value maps. Columns missing from one side count as empty.
    /// </summary>
    /// <param name="before">Values before the change (empty for a new webhook).</param>
    /// <param name="after">Values after the change (empty for a deleted webhook).</param>
    /// <param name="secretColumns">Columns whose values are replaced by <see cref="SECRET_SET"/>.</param>
    /// <param name="ignoredColumns">Columns left out (runtime state, ID, time stamp).</param>
    /// <returns>Changed fields, ordered by column name.</returns>
    public static IReadOnlyList<WebhookFieldChange> Build(
        IReadOnlyDictionary<string, object?> before,
        IReadOnlyDictionary<string, object?> after,
        IEnumerable<string> secretColumns,
        IEnumerable<string> ignoredColumns)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);

        var secrets = new HashSet<string>(secretColumns ?? [], StringComparer.OrdinalIgnoreCase);
        var ignored = new HashSet<string>(ignoredColumns ?? [], StringComparer.OrdinalIgnoreCase);
        var columns = new SortedSet<string>(before.Keys.Concat(after.Keys), StringComparer.OrdinalIgnoreCase);
        var changes = new List<WebhookFieldChange>();

        foreach (string column in columns)
        {
            if (ignored.Contains(column))
            {
                continue;
            }

            string? oldValue = Format(before.GetValueOrDefault(column));
            string? newValue = Format(after.GetValueOrDefault(column));
            if (string.Equals(oldValue, newValue, StringComparison.Ordinal))
            {
                continue;
            }

            changes.Add(secrets.Contains(column)
                ? new WebhookFieldChange(column, MaskSecret(oldValue), MaskSecret(newValue), true)
                : new WebhookFieldChange(column, oldValue, newValue));
        }

        return changes;
    }

    /// <summary>
    /// Action of an update: <see cref="WebhookChangeAction.SecretRotated"/> when a secret changed, else
    /// <see cref="WebhookChangeAction.Enabled"/> / <see cref="WebhookChangeAction.Disabled"/> when the enabled column changed,
    /// else <see cref="WebhookChangeAction.Updated"/>. <see langword="null"/> when nothing changed.
    /// </summary>
    public static WebhookChangeAction? ResolveUpdateAction(IReadOnlyList<WebhookFieldChange> changes, string enabledColumn)
    {
        ArgumentNullException.ThrowIfNull(changes);

        if (changes.Count == 0)
        {
            return null;
        }

        if (changes.Any(c => c.Secret))
        {
            return WebhookChangeAction.SecretRotated;
        }

        var enabled = changes.FirstOrDefault(c => string.Equals(c.Field, enabledColumn, StringComparison.OrdinalIgnoreCase));
        if (enabled is not null)
        {
            return string.Equals(enabled.After, bool.TrueString, StringComparison.OrdinalIgnoreCase)
                ? WebhookChangeAction.Enabled
                : WebhookChangeAction.Disabled;
        }

        return WebhookChangeAction.Updated;
    }

    /// <summary>
    /// Serializes changes for <c>ChangeHistoryChangesJson</c>.
    /// </summary>
    public static string ToJson(IReadOnlyList<WebhookFieldChange> changes) => JsonSerializer.Serialize(changes, jsonOptions);

    /// <summary>
    /// Reads <c>ChangeHistoryChangesJson</c>.
    /// </summary>
    public static IReadOnlyList<WebhookFieldChange> FromJson(string? json) =>
        string.IsNullOrWhiteSpace(json) ? [] : JsonSerializer.Deserialize<List<WebhookFieldChange>>(json, jsonOptions) ?? [];

    private static string? MaskSecret(string? value) => value is null ? null : SECRET_SET;

    /// <summary>
    /// Formats a column value;empty values (null, DBNull, empty string) become <see langword="null"/>.
    /// </summary>
    internal static string? Format(object? value) => value switch
    {
        null or DBNull => null,
        string s => s.Length == 0 ? null : s,
        bool b => b ? bool.TrueString : bool.FalseString,
        DateTime d => d.ToString("O", CultureInfo.InvariantCulture),
        DateTimeOffset d => d.ToString("O", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString(),
    };
}
