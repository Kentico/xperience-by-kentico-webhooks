using System.Security.Cryptography;
using System.Text;

namespace WebhookReceiver;

/// <summary>
/// Result of checking a received request's Standard Webhooks signature.
/// <c>Checked</c> is false (and <c>Valid</c> null) when the endpoint has no secret configured.
/// </summary>
public sealed record SignatureCheck(bool Checked, bool? Valid, string Reason);

/// <summary>
/// Standard Webhooks signing and verification (https://www.standardwebhooks.com/), written
/// independently of the library so the two cross-check each other.
/// </summary>
public static class StandardWebhooks
{
    public const string IdHeader = "webhook-id";
    public const string TimestampHeader = "webhook-timestamp";
    public const string SignatureHeader = "webhook-signature";

    private const string SecretPrefix = "whsec_";
    private const string SignatureVersion = "v1";
    private static readonly TimeSpan tolerance = TimeSpan.FromMinutes(5);

    /// <summary>Decodes a <c>whsec_</c> secret (the prefix is optional) to its key bytes.</summary>
    public static bool TryDecodeSecret(string? secret, out byte[] key)
    {
        key = [];
        if (string.IsNullOrWhiteSpace(secret))
        {
            return false;
        }

        string encoded = secret.StartsWith(SecretPrefix, StringComparison.Ordinal) ? secret[SecretPrefix.Length..] : secret;
        try
        {
            key = Convert.FromBase64String(encoded);
            return key.Length > 0;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>Returns the <c>v1,&lt;base64&gt;</c> signature of <c>{id}.{timestamp}.{body}</c>.</summary>
    public static string Sign(byte[] key, string messageId, long timestamp, ReadOnlySpan<byte> body) =>
        $"{SignatureVersion},{Convert.ToBase64String(ComputeHash(key, messageId, timestamp, body))}";

    /// <summary>Checks the Standard Webhooks headers of a received request against the endpoint secret.</summary>
    public static SignatureCheck Verify(string? secret, IReadOnlyDictionary<string, string> headers, ReadOnlySpan<byte> body, DateTimeOffset now)
    {
        if (string.IsNullOrEmpty(secret))
        {
            return new(false, null, "No secret configured for this endpoint");
        }

        if (!TryDecodeSecret(secret, out byte[] key))
        {
            return new(true, false, "Endpoint secret is not valid base64");
        }

        if (!headers.TryGetValue(IdHeader, out string? messageId) || messageId.Length == 0)
        {
            return new(true, false, $"Missing {IdHeader} header");
        }

        if (!headers.TryGetValue(TimestampHeader, out string? timestampText) || timestampText.Length == 0)
        {
            return new(true, false, $"Missing {TimestampHeader} header");
        }

        if (!headers.TryGetValue(SignatureHeader, out string? signatures) || signatures.Length == 0)
        {
            return new(true, false, $"Missing {SignatureHeader} header");
        }

        if (!long.TryParse(timestampText, out long timestamp))
        {
            return new(true, false, $"{TimestampHeader} is not a Unix timestamp");
        }

        var age = now - DateTimeOffset.FromUnixTimeSeconds(timestamp);
        if (age > tolerance)
        {
            return new(true, false, "Timestamp is too old");
        }

        if (age < -tolerance)
        {
            return new(true, false, "Timestamp is too new");
        }

        byte[] expected = ComputeHash(key, messageId, timestamp, body);

        // Space-separated list of "<version>,<base64>"; any v1 match is valid (secret rotation sends several)
        return signatures.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(candidate => MatchesV1(candidate, expected))
            ? new(true, true, "Valid")
            : new(true, false, "No matching v1 signature");
    }

    private static bool MatchesV1(string candidate, byte[] expected)
    {
        int comma = candidate.IndexOf(',');
        if (comma <= 0 || candidate[..comma] != SignatureVersion)
        {
            return false;
        }

        try
        {
            return CryptographicOperations.FixedTimeEquals(Convert.FromBase64String(candidate[(comma + 1)..]), expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static byte[] ComputeHash(byte[] key, string messageId, long timestamp, ReadOnlySpan<byte> body)
    {
        byte[] prefix = Encoding.UTF8.GetBytes($"{messageId}.{timestamp}.");
        byte[] content = new byte[prefix.Length + body.Length];
        prefix.CopyTo(content, 0);
        body.CopyTo(content.AsSpan(prefix.Length));

        return HMACSHA256.HashData(key, content);
    }
}
