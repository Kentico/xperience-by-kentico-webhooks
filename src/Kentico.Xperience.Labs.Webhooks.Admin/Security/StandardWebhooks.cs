using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Security;

/// <summary>
/// Result of <c>StandardWebhooks.Verify</c>.
/// </summary>
public enum StandardWebhooksVerificationResult
{
    /// <summary>
    /// One of the signatures matches one of the secrets and the timestamp is in the tolerance window.
    /// </summary>
    Valid = 0,

    /// <summary>
    /// <c>webhook-id</c>, <c>webhook-timestamp</c>, or <c>webhook-signature</c> is missing or empty.
    /// </summary>
    MissingHeaders = 1,

    /// <summary>
    /// <c>webhook-timestamp</c> is not a Unix timestamp in seconds.
    /// </summary>
    InvalidTimestamp = 2,

    /// <summary>
    /// The timestamp is older than the tolerance allows.
    /// </summary>
    TimestampTooOld = 3,

    /// <summary>
    /// The timestamp is further in the future than the tolerance allows.
    /// </summary>
    TimestampTooNew = 4,

    /// <summary>
    /// No <c>v1</c> signature matches any secret.
    /// </summary>
    InvalidSignature = 5,
}

/// <summary>
/// Standard Webhooks (https://www.standardwebhooks.com) symmetric signatures: HMAC-SHA256 over
/// <c>{webhook-id}.{webhook-timestamp}.{body}</c>, sent as space-separated <c>v1,&lt;base64&gt;</c> values.
/// Secrets are <c>whsec_</c> + base64 key bytes; raw base64 is accepted too.
/// </summary>
public static class StandardWebhooks
{
    /// <summary>
    /// Message ID header.
    /// </summary>
    public const string HEADER_ID = "webhook-id";

    /// <summary>
    /// Unix timestamp (seconds) header.
    /// </summary>
    public const string HEADER_TIMESTAMP = "webhook-timestamp";

    /// <summary>
    /// Signature header.
    /// </summary>
    public const string HEADER_SIGNATURE = "webhook-signature";

    /// <summary>
    /// Prefix of symmetric secrets.
    /// </summary>
    public const string SECRET_PREFIX = "whsec_";

    /// <summary>
    /// Default allowed difference between the timestamp and the current time.
    /// </summary>
    public static readonly TimeSpan DefaultTolerance = TimeSpan.FromMinutes(5);

    private const string SIGNATURE_VERSION = "v1";
    private const int SECRET_BYTES = 32;

    /// <summary>
    /// Generates a secret: <c>whsec_</c> + base64 of 32 random bytes.
    /// </summary>
    public static string GenerateSecret() => SECRET_PREFIX + Convert.ToBase64String(RandomNumberGenerator.GetBytes(SECRET_BYTES));

    /// <summary>
    /// Decodes a secret (<c>whsec_</c> prefix optional, missing base64 padding allowed) to key bytes.
    /// </summary>
    /// <exception cref="FormatException">The secret is not base64.</exception>
    public static byte[] DecodeSecret(string secret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(secret);

        string value = secret.StartsWith(SECRET_PREFIX, StringComparison.Ordinal) ? secret[SECRET_PREFIX.Length..] : secret;
        value = value.Trim();
        int remainder = value.Length % 4;
        if (remainder is 2 or 3)
        {
            value += new string('=', 4 - remainder);
        }

        byte[] key = Convert.FromBase64String(value);
        if (key.Length == 0)
        {
            throw new FormatException("The secret is empty.");
        }

        return key;
    }

    /// <summary>
    /// Signs a message with every secret.
    /// </summary>
    /// <param name="messageId">Value of the <c>webhook-id</c> header.</param>
    /// <param name="timestamp">Value of the <c>webhook-timestamp</c> header (whole seconds are used).</param>
    /// <param name="body">Exact request body.</param>
    /// <param name="secrets">One or more secrets, for example the current and the previous one during rotation.</param>
    /// <returns>The <c>webhook-signature</c> header value: one <c>v1,&lt;base64&gt;</c> per secret, space separated.</returns>
    public static string Sign(string messageId, DateTimeOffset timestamp, ReadOnlySpan<byte> body, IEnumerable<string> secrets)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);
        ArgumentNullException.ThrowIfNull(secrets);

        byte[] content = BuildSignedContent(messageId, ToUnixSeconds(timestamp), body);
        var signatures = new List<string>();
        foreach (string secret in secrets)
        {
            signatures.Add($"{SIGNATURE_VERSION},{Convert.ToBase64String(HMACSHA256.HashData(DecodeSecret(secret), content))}");
        }

        if (signatures.Count == 0)
        {
            throw new ArgumentException("At least one secret is required.", nameof(secrets));
        }

        return string.Join(' ', signatures);
    }

    /// <summary>
    /// Signs a message with one secret.
    /// </summary>
    public static string Sign(string messageId, DateTimeOffset timestamp, ReadOnlySpan<byte> body, string secret) =>
        Sign(messageId, timestamp, body, [secret]);

    /// <summary>
    /// The <c>webhook-timestamp</c> header value for <paramref name="timestamp"/>.
    /// </summary>
    public static string FormatTimestamp(DateTimeOffset timestamp) => ToUnixSeconds(timestamp).ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Verifies the Standard Webhooks headers of a request. Signatures are compared in constant time.
    /// </summary>
    /// <param name="messageId">The <c>webhook-id</c> header.</param>
    /// <param name="timestamp">The <c>webhook-timestamp</c> header.</param>
    /// <param name="signatureHeader">The <c>webhook-signature</c> header.</param>
    /// <param name="body">Exact request body.</param>
    /// <param name="secrets">Accepted secrets. Secrets that cannot be decoded are skipped.</param>
    /// <param name="now">Current time.</param>
    /// <param name="tolerance">Allowed timestamp difference in both directions. Default <see cref="DefaultTolerance"/>.</param>
    public static StandardWebhooksVerificationResult Verify(
        string? messageId,
        string? timestamp,
        string? signatureHeader,
        ReadOnlySpan<byte> body,
        IEnumerable<string> secrets,
        DateTimeOffset now,
        TimeSpan? tolerance = null)
    {
        ArgumentNullException.ThrowIfNull(secrets);

        if (string.IsNullOrWhiteSpace(messageId) || string.IsNullOrWhiteSpace(timestamp) || string.IsNullOrWhiteSpace(signatureHeader))
        {
            return StandardWebhooksVerificationResult.MissingHeaders;
        }

        if (!long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out long seconds))
        {
            return StandardWebhooksVerificationResult.InvalidTimestamp;
        }

        long window = (long)(tolerance ?? DefaultTolerance).TotalSeconds;
        long current = now.ToUnixTimeSeconds();
        if (seconds < current - window)
        {
            return StandardWebhooksVerificationResult.TimestampTooOld;
        }
        if (seconds > current + window)
        {
            return StandardWebhooksVerificationResult.TimestampTooNew;
        }

        var candidates = ParseSignatures(signatureHeader);
        if (candidates.Count == 0)
        {
            return StandardWebhooksVerificationResult.InvalidSignature;
        }

        byte[] content = BuildSignedContent(messageId, seconds, body);
        bool match = false;
        foreach (string secret in secrets)
        {
            byte[] key;
            try
            {
                key = DecodeSecret(secret);
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException)
            {
                continue;
            }

            byte[] expected = HMACSHA256.HashData(key, content);
            foreach (byte[] candidate in candidates)
            {
                // Check every pair so timing does not depend on which signature matched.
                match |= CryptographicOperations.FixedTimeEquals(expected, candidate);
            }
        }

        return match ? StandardWebhooksVerificationResult.Valid : StandardWebhooksVerificationResult.InvalidSignature;
    }

    /// <summary>
    /// Verifies a request from its headers (case-insensitive lookup is the caller's responsibility).
    /// </summary>
    public static StandardWebhooksVerificationResult Verify(
        IReadOnlyDictionary<string, string> headers,
        ReadOnlySpan<byte> body,
        IEnumerable<string> secrets,
        DateTimeOffset now,
        TimeSpan? tolerance = null)
    {
        ArgumentNullException.ThrowIfNull(headers);

        headers.TryGetValue(HEADER_ID, out string? id);
        headers.TryGetValue(HEADER_TIMESTAMP, out string? ts);
        headers.TryGetValue(HEADER_SIGNATURE, out string? signature);

        return Verify(id, ts, signature, body, secrets, now, tolerance);
    }

    private static List<byte[]> ParseSignatures(string header)
    {
        var result = new List<byte[]>();
        foreach (string part in header.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int comma = part.IndexOf(',', StringComparison.Ordinal);
            if (comma <= 0 || !part.AsSpan(0, comma).SequenceEqual(SIGNATURE_VERSION))
            {
                continue;
            }

            string value = part[(comma + 1)..];
            byte[] buffer = new byte[(value.Length * 3 / 4) + 3];
            if (Convert.TryFromBase64String(value, buffer, out int written) && written > 0)
            {
                result.Add(buffer[..written]);
            }
        }

        return result;
    }

    private static byte[] BuildSignedContent(string messageId, long unixSeconds, ReadOnlySpan<byte> body)
    {
        byte[] prefix = Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{messageId}.{unixSeconds}."));
        byte[] content = new byte[prefix.Length + body.Length];
        prefix.CopyTo(content, 0);
        body.CopyTo(content.AsSpan(prefix.Length));

        return content;
    }

    private static long ToUnixSeconds(DateTimeOffset timestamp) => timestamp.ToUnixTimeSeconds();
}
