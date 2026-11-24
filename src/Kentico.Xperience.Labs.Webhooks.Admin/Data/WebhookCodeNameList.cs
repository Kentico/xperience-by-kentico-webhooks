using System.Text.Json;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Data;

/// <summary>
/// Reads and writes the JSON array columns of webhooks (event types, filters, notified users).
/// </summary>
public static class WebhookCodeNameList
{
    /// <summary>
    /// Parses a JSON array of strings. Empty or invalid values give an empty list.
    /// </summary>
    public static IReadOnlyList<string> Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<string?>>(json)?
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Select(v => v!)
                .ToList() ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>
    /// Serializes values as a JSON array (trimmed, distinct, original order); an empty list gives an empty string.
    /// </summary>
    public static string Serialize(IEnumerable<string?>? values)
    {
        var list = (values ?? [])
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return list.Count == 0 ? string.Empty : JsonSerializer.Serialize(list);
    }
}
