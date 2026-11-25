using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Outgoing;

/// <summary>
/// Removes and obfuscates fields in a JSON payload before it leaves Xperience: keep only allowed fields,
/// remove fields, or replace values with their SHA-256 hash (for example email addresses).
/// </summary>
/// <remarks>
/// Paths are dot separated property names relative to the filtered node, for example <c>contact.email</c>.
/// Arrays are walked through: <c>items.price</c> applies to the <c>price</c> of every element of <c>items</c>.
/// Property names match case-insensitively. Order of application: allow, remove, hash.
/// </remarks>
/// <example>
/// <code>
/// var filter = new WebhookPayloadFilter()
///     .Allow("contactGuid", "email", "firstName")
///     .Hash("email");
/// JsonNode filtered = filter.Apply(JsonNode.Parse(json)!);
/// </code>
/// </example>
public sealed class WebhookPayloadFilter
{
    private readonly List<string[]> allowed = [];
    private readonly List<string[]> removed = [];
    private readonly List<string[]> hashed = [];

    /// <summary>
    /// Keeps only these paths (and the objects that contain them). Without any allowed path, everything is kept.
    /// </summary>
    public WebhookPayloadFilter Allow(params string[] paths)
    {
        allowed.AddRange(Parse(paths));
        return this;
    }

    /// <summary>
    /// Removes these paths.
    /// </summary>
    public WebhookPayloadFilter Remove(params string[] paths)
    {
        removed.AddRange(Parse(paths));
        return this;
    }

    /// <summary>
    /// Replaces the values at these paths with the lowercase hex SHA-256 hash of the trimmed, lowercased value
    /// (strings; other values use their JSON text). Null values stay null.
    /// </summary>
    public WebhookPayloadFilter Hash(params string[] paths)
    {
        hashed.AddRange(Parse(paths));
        return this;
    }

    /// <summary>
    /// Applies the filter to a copy of <paramref name="node"/>; the input is not changed.
    /// </summary>
    public JsonNode Apply(JsonNode node)
    {
        ArgumentNullException.ThrowIfNull(node);

        var result = node.DeepClone();
        if (allowed.Count > 0)
        {
            result = KeepAllowed(result, allowed) ?? new JsonObject();
        }
        foreach (string[] path in removed)
        {
            RemovePath(result, path, 0);
        }
        foreach (string[] path in hashed)
        {
            HashPath(result, path, 0);
        }

        return result;
    }

    /// <summary>
    /// Applies the filter to a JSON element.
    /// </summary>
    public JsonElement Apply(JsonElement element)
    {
        var node = JsonNode.Parse(element.GetRawText()) ?? throw new ArgumentException("The element is JSON null.", nameof(element));

        return JsonSerializer.SerializeToElement(Apply(node));
    }

    /// <summary>
    /// SHA-256 of the trimmed, lowercased value as lowercase hex.
    /// </summary>
    public static string HashValue(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value.Trim().ToLowerInvariant())));
    }

    private static List<string[]> Parse(string[] paths)
    {
        ArgumentNullException.ThrowIfNull(paths);

        var result = new List<string[]>(paths.Length);
        foreach (string path in paths)
        {
            string[] segments = (path ?? string.Empty).Split('.', StringSplitOptions.TrimEntries);
            if (segments.Length == 0 || segments.Any(string.IsNullOrEmpty))
            {
                throw new ArgumentException($"'{path}' is not a valid path. Use dot separated property names, for example 'contact.email'.", nameof(paths));
            }

            result.Add(segments);
        }

        return result;
    }

    private static JsonNode? KeepAllowed(JsonNode? node, List<string[]> paths)
    {
        switch (node)
        {
            case JsonArray array:
                var newArray = new JsonArray();
                foreach (var item in array)
                {
                    newArray.Add(KeepAllowed(item?.DeepClone(), paths));
                }
                return newArray;

            case JsonObject obj:
                var newObject = new JsonObject();
                foreach (var (name, value) in obj)
                {
                    var matching = paths.Where(p => string.Equals(p[0], name, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (matching.Count == 0)
                    {
                        continue;
                    }

                    if (matching.Any(p => p.Length == 1))
                    {
                        newObject[name] = value?.DeepClone();
                    }
                    else
                    {
                        var child = KeepAllowed(value?.DeepClone(), [.. matching.Select(p => p[1..])]);
                        if (child is not null)
                        {
                            newObject[name] = child;
                        }
                    }
                }
                return newObject;

            default:
                // A scalar where an object was expected: the deeper path does not exist.
                return null;
        }
    }

    private static void RemovePath(JsonNode? node, string[] path, int index)
    {
        switch (node)
        {
            case JsonArray array:
                foreach (var item in array)
                {
                    RemovePath(item, path, index);
                }
                break;

            case JsonObject obj:
                foreach (string name in obj.Select(p => p.Key).Where(k => string.Equals(k, path[index], StringComparison.OrdinalIgnoreCase)).ToList())
                {
                    if (index == path.Length - 1)
                    {
                        obj.Remove(name);
                    }
                    else
                    {
                        RemovePath(obj[name], path, index + 1);
                    }
                }
                break;
            default:
                break;
        }
    }

    private static void HashPath(JsonNode? node, string[] path, int index)
    {
        switch (node)
        {
            case JsonArray array:
                foreach (var item in array)
                {
                    HashPath(item, path, index);
                }
                break;

            case JsonObject obj:
                foreach (string name in obj.Select(p => p.Key).Where(k => string.Equals(k, path[index], StringComparison.OrdinalIgnoreCase)).ToList())
                {
                    if (index < path.Length - 1)
                    {
                        HashPath(obj[name], path, index + 1);
                        continue;
                    }

                    obj[name] = obj[name] switch
                    {
                        JsonArray values => new JsonArray([.. values.Select(v => (JsonNode?)HashNode(v))]),
                        var value => HashNode(value),
                    };
                }
                break;
            default:
                break;
        }
    }

    private static JsonValue? HashNode(JsonNode? value)
    {
        if (value is null)
        {
            return null;
        }

        string text = value is JsonValue v && v.TryGetValue(out string? s) ? s : value.ToJsonString();

        return JsonValue.Create(HashValue(text));
    }
}
