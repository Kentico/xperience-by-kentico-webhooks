using System.Text;
using System.Text.Json;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Logging;

/// <summary>
/// Redacts headers and URLs and truncates bodies before they are written to the call log (pure). The redacted headers
/// are a fixed list (<see cref="AlwaysRedactedHeaders"/>); each webhook's own credential header is redacted where the
/// headers are captured (outgoing sender, incoming request handler). Further changes to stored rows: a
/// <c>CallLogInfo.TYPEINFO.Events.Insert.Before</c> and <c>Update.Before</c> handler.
/// </summary>
internal sealed class WebhookCallLogRedactor
{
    public const string REDACTED = "[redacted]";

    /// <summary>
    /// Headers whose values are always replaced by <see cref="REDACTED"/> (name kept). Case insensitive.
    /// </summary>
    public static readonly IReadOnlyList<string> AlwaysRedactedHeaders =
    [
        "Authorization",
        "Proxy-Authorization",
        "Cookie",
        "Set-Cookie",
        "webhook-signature",
        "X-Api-Key",
    ];

    private static readonly HashSet<string> alwaysRedacted = new(AlwaysRedactedHeaders, StringComparer.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions headerJsonOptions = new() { WriteIndented = false };

    private readonly int maxBodyBytes;

    public WebhookCallLogRedactor(int maxBodyBytes) => this.maxBodyBytes = Math.Max(0, maxBodyBytes);

    public static WebhookCallLogRedactor FromOptions(KenticoLabsWebhooksOptions options) => new(options.MaxLoggedBodyBytes);

    /// <summary>
    /// Whether the header is in <see cref="AlwaysRedactedHeaders"/>.
    /// </summary>
    public static bool IsAlwaysRedacted(string name) => alwaysRedacted.Contains(name);

    /// <summary>
    /// Headers as a JSON object (name → value), <see cref="AlwaysRedactedHeaders"/> replaced by <see cref="REDACTED"/>.
    /// </summary>
    public static string? RedactHeaders(IEnumerable<KeyValuePair<string, string>>? headers)
    {
        if (headers is null)
        {
            return null;
        }

        var result = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in headers)
        {
            string redacted = IsAlwaysRedacted(name) ? REDACTED : value;
            result[name] = result.TryGetValue(name, out string? existing) ? $"{existing}, {redacted}" : redacted;
        }

        return result.Count == 0 ? null : JsonSerializer.Serialize(result, headerJsonOptions);
    }

    /// <summary>
    /// Body as text, truncated to the configured number of UTF-8 bytes. Binary bodies are summarized.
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

        return Truncate(text);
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

    /// <summary>
    /// URL with query string values (and the fragment) replaced by <see cref="REDACTED"/>; keys and the path stay.
    /// Query strings often carry capability tokens (<c>?code=</c>, <c>?sig=</c>). A part without <c>=</c> counts as a value.
    /// </summary>
    public static string MaskUrl(string url)
    {
        ArgumentNullException.ThrowIfNull(url);

        int fragment = url.IndexOf('#', StringComparison.Ordinal);
        string beforeFragment = fragment >= 0 ? url[..fragment] : url;
        string maskedFragment = string.Empty;
        if (fragment >= 0)
        {
            maskedFragment = fragment == url.Length - 1 ? "#" : "#" + REDACTED;
        }

        int query = beforeFragment.IndexOf('?', StringComparison.Ordinal);
        if (query < 0)
        {
            return beforeFragment + maskedFragment;
        }

        var parts = beforeFragment[(query + 1)..].Split('&').Select(MaskQueryPart);

        return $"{beforeFragment[..(query + 1)]}{string.Join('&', parts)}{maskedFragment}";
    }

    private static string MaskQueryPart(string part)
    {
        if (part.Length == 0)
        {
            return part;
        }

        int equals = part.IndexOf('=', StringComparison.Ordinal);
        if (equals < 0)
        {
            return REDACTED;
        }

        return equals == part.Length - 1 ? part : part[..(equals + 1)] + REDACTED;
    }
}
