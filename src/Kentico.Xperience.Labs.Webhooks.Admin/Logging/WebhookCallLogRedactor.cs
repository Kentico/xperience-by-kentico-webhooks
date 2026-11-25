using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Logging;

/// <summary>
/// Redacts and truncates headers and bodies before they are written to the call log (pure).
/// </summary>
internal sealed class WebhookCallLogRedactor
{
    public const string REDACTED = "[redacted]";

    private static readonly JsonSerializerOptions headerJsonOptions = new() { WriteIndented = false };

    private readonly HashSet<string> redactedHeaders;
    private readonly HashSet<string> redactedFields;
    private readonly int maxBodyBytes;

    public WebhookCallLogRedactor(IEnumerable<string> redactedHeaders, IEnumerable<string> redactedFields, int maxBodyBytes)
    {
        this.redactedHeaders = new HashSet<string>(redactedHeaders ?? [], StringComparer.OrdinalIgnoreCase);
        this.redactedFields = new HashSet<string>(redactedFields ?? [], StringComparer.OrdinalIgnoreCase);
        this.maxBodyBytes = Math.Max(0, maxBodyBytes);
    }

    public static WebhookCallLogRedactor FromOptions(KenticoLabsWebhooksOptions options) =>
        new(
            (IEnumerable<string>?)options.RedactedHeaders ?? KenticoLabsWebhooksOptions.DefaultRedactedHeaders,
            options.RedactedFields ?? [],
            options.MaxLoggedBodyBytes);

    /// <summary>
    /// Headers as a JSON object (name → value), configured headers replaced by <see cref="REDACTED"/>.
    /// </summary>
    public string? RedactHeaders(IEnumerable<KeyValuePair<string, string>>? headers)
    {
        if (headers is null)
        {
            return null;
        }

        var result = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in headers)
        {
            string redacted = redactedHeaders.Contains(name) ? REDACTED : value;
            result[name] = result.TryGetValue(name, out string? existing) ? $"{existing}, {redacted}" : redacted;
        }

        return result.Count == 0 ? null : JsonSerializer.Serialize(result, headerJsonOptions);
    }

    /// <summary>
    /// Body as text: JSON bodies with configured fields replaced by <see cref="REDACTED"/> (at any depth),
    /// then truncated to the configured number of UTF-8 bytes. Binary bodies are summarized.
    /// </summary>
    public string? RedactBody(ReadOnlyMemory<byte> body, string? contentType)
    {
        if (body.IsEmpty)
        {
            return null;
        }

        string text;
        try
        {
            text = new UTF8Encoding(false, true).GetString(body.Span);
        }
        catch (DecoderFallbackException)
        {
            return $"[binary body, {body.Length} bytes, {contentType ?? "no content type"}]";
        }

        if (redactedFields.Count > 0 && LooksLikeJson(text, contentType))
        {
            text = RedactJson(text);
        }

        return Truncate(text);
    }

    /// <summary>
    /// Redacts configured fields of a JSON text; returns the input when it is not JSON.
    /// </summary>
    public string RedactJson(string json)
    {
        try
        {
            var node = JsonNode.Parse(json);
            if (node is null)
            {
                return json;
            }

            Redact(node);

            return node.ToJsonString();
        }
        catch (JsonException)
        {
            return json;
        }
    }

    /// <summary>
    /// Cuts the text to the configured number of UTF-8 bytes (on a character boundary) and notes how much was removed.
    /// </summary>
    public string Truncate(string text)
    {
        int bytes = Encoding.UTF8.GetByteCount(text);
        if (bytes <= maxBodyBytes)
        {
            return text;
        }

        // Character count that fits the byte budget.
        int length = 0;
        int used = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            if (used + rune.Utf8SequenceLength > maxBodyBytes)
            {
                break;
            }

            used += rune.Utf8SequenceLength;
            length += rune.Utf16SequenceLength;
        }

        return $"{text[..length]}… [truncated {bytes - used} of {bytes} bytes]";
    }

    private void Redact(JsonNode node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (string name in obj.Select(p => p.Key).ToList())
                {
                    if (redactedFields.Contains(name))
                    {
                        obj[name] = REDACTED;
                    }
                    else if (obj[name] is { } child)
                    {
                        Redact(child);
                    }
                }
                break;

            case JsonArray array:
                foreach (var item in array.OfType<JsonNode>())
                {
                    Redact(item);
                }
                break;

            default:
                break;
        }
    }

    private static bool LooksLikeJson(string text, string? contentType)
    {
        if (contentType?.Contains("json", StringComparison.OrdinalIgnoreCase) == true)
        {
            return true;
        }

        string trimmed = text.TrimStart();

        return trimmed.StartsWith('{') || trimmed.StartsWith('[');
    }
}
