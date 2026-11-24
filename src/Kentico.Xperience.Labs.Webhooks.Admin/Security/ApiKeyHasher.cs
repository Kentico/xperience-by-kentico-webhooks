using System.Security.Cryptography;
using System.Text;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Security;

/// <summary>
/// API keys for incoming webhooks that cannot be signed. Only the SHA-256 hash is stored.
/// </summary>
public static class ApiKeyHasher
{
    /// <summary>
    /// Prefix of generated keys.
    /// </summary>
    public const string KEY_PREFIX = "whk_";

    /// <summary>
    /// Prefix of stored hashes.
    /// </summary>
    public const string HASH_PREFIX = "sha256:";

    private const int KEY_BYTES = 32;

    /// <summary>
    /// Generates a key: <c>whk_</c> + base64url of 32 random bytes. Show it once; store only <see cref="Hash"/>.
    /// </summary>
    public static string GenerateKey() =>
        KEY_PREFIX + Convert.ToBase64String(RandomNumberGenerator.GetBytes(KEY_BYTES)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>
    /// Hash stored for a key: <c>sha256:</c> + lowercase hex.
    /// </summary>
    public static string Hash(string apiKey)
    {
        ArgumentException.ThrowIfNullOrEmpty(apiKey);

        return HASH_PREFIX + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(apiKey)));
    }

    /// <summary>
    /// Checks a presented key against a stored hash in constant time.
    /// </summary>
    public static bool Verify(string? apiKey, string? storedHash)
    {
        if (string.IsNullOrEmpty(apiKey) || string.IsNullOrEmpty(storedHash) || !storedHash.StartsWith(HASH_PREFIX, StringComparison.Ordinal))
        {
            return false;
        }

        byte[] expected;
        try
        {
            expected = Convert.FromHexString(storedHash.AsSpan(HASH_PREFIX.Length));
        }
        catch (FormatException)
        {
            return false;
        }

        byte[] actual = SHA256.HashData(Encoding.UTF8.GetBytes(apiKey));

        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    /// <summary>
    /// Checks a presented key against any of the stored hashes (current and previous during rotation).
    /// </summary>
    public static bool VerifyAny(string? apiKey, IEnumerable<string?> storedHashes)
    {
        ArgumentNullException.ThrowIfNull(storedHashes);

        bool match = false;
        foreach (string? hash in storedHashes)
        {
            match |= Verify(apiKey, hash);
        }

        return match;
    }
}
