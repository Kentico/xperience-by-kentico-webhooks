using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Security;

/// <summary>
/// Encrypts values stored in the database (signing secrets, outgoing credentials).
/// </summary>
public interface IWebhookSecretProtector
{
    /// <summary>
    /// Whether the key comes from <c>CMSHashStringSalt</c> because <c>KenticoLabsWebhooks:SecretEncryptionKey</c> is not set.
    /// </summary>
    public bool UsesFallbackKey { get; }

    /// <summary>
    /// Encrypts <paramref name="plaintext"/>. The result starts with a version prefix (<c>v1:</c>).
    /// </summary>
    public string Protect(string plaintext);

    /// <summary>
    /// Decrypts a value from <see cref="Protect"/>.
    /// </summary>
    /// <exception cref="WebhookSecretUnprotectException">The value is malformed, tampered with, or was encrypted with another key.</exception>
    public string Unprotect(string protectedValue);

    /// <summary>
    /// Decrypts a value from <see cref="Protect"/>; <see langword="false"/> when it cannot be decrypted with this environment's key.
    /// </summary>
    public bool TryUnprotect(string? protectedValue, [NotNullWhen(true)] out string? plaintext);
}

/// <summary>
/// A protected value cannot be decrypted.
/// </summary>
public sealed class WebhookSecretUnprotectException : Exception
{
    /// <summary>
    /// Creates the exception.
    /// </summary>
    public WebhookSecretUnprotectException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// AES-256-GCM with a key derived by HKDF-SHA256 from <c>KenticoLabsWebhooks:SecretEncryptionKey</c>,
/// or from <c>CMSHashStringSalt</c> when that is not set. Format: <c>v1:</c> + base64(nonce | ciphertext | tag).
/// </summary>
internal sealed class WebhookSecretProtector : IWebhookSecretProtector
{
    internal const string HASH_STRING_SALT_KEY = "CMSHashStringSalt";
    internal const string VERSION_PREFIX = "v1:";

    private const int KEY_BYTES = 32;
    private const int NONCE_BYTES = 12;
    private const int TAG_BYTES = 16;

    private static readonly byte[] hkdfInfo = Encoding.UTF8.GetBytes("Kentico.Xperience.Labs.Webhooks/secret-protector/v1");
    private static readonly byte[] hkdfSalt = Encoding.UTF8.GetBytes("Kentico.Xperience.Labs.Webhooks");
    private static readonly byte[] associatedData = Encoding.UTF8.GetBytes(VERSION_PREFIX);

    private readonly Lazy<byte[]> key;

    public WebhookSecretProtector(IOptions<KenticoLabsWebhooksOptions> options, IConfiguration configuration)
    {
        string? configured = options.Value.SecretEncryptionKey;
        UsesFallbackKey = string.IsNullOrEmpty(configured);
        string? material = UsesFallbackKey ? configuration[HASH_STRING_SALT_KEY] : configured;

        key = new Lazy<byte[]>(() =>
        {
            if (string.IsNullOrEmpty(material))
            {
                throw new InvalidOperationException(
                    $"No key to encrypt webhook secrets. Set {KenticoLabsWebhooksOptions.SECTION_NAME}:{nameof(KenticoLabsWebhooksOptions.SecretEncryptionKey)} or {HASH_STRING_SALT_KEY}.");
            }

            return DeriveKey(material);
        });
    }

    public bool UsesFallbackKey { get; }

    public string Protect(string plaintext)
    {
        ArgumentNullException.ThrowIfNull(plaintext);

        byte[] data = Encoding.UTF8.GetBytes(plaintext);
        byte[] output = new byte[NONCE_BYTES + data.Length + TAG_BYTES];
        var nonce = output.AsSpan(0, NONCE_BYTES);
        RandomNumberGenerator.Fill(nonce);

        using var aes = new AesGcm(key.Value, TAG_BYTES);
        aes.Encrypt(nonce, data, output.AsSpan(NONCE_BYTES, data.Length), output.AsSpan(NONCE_BYTES + data.Length, TAG_BYTES), associatedData);

        return VERSION_PREFIX + Convert.ToBase64String(output);
    }

    public string Unprotect(string protectedValue)
    {
        if (string.IsNullOrEmpty(protectedValue) || !protectedValue.StartsWith(VERSION_PREFIX, StringComparison.Ordinal))
        {
            throw new WebhookSecretUnprotectException("The value has no supported version prefix.");
        }

        byte[] input;
        try
        {
            input = Convert.FromBase64String(protectedValue[VERSION_PREFIX.Length..]);
        }
        catch (FormatException ex)
        {
            throw new WebhookSecretUnprotectException("The value is not valid base64.", ex);
        }

        if (input.Length < NONCE_BYTES + TAG_BYTES)
        {
            throw new WebhookSecretUnprotectException("The value is too short.");
        }

        int dataLength = input.Length - NONCE_BYTES - TAG_BYTES;
        byte[] plaintext = new byte[dataLength];
        try
        {
            using var aes = new AesGcm(key.Value, TAG_BYTES);
            aes.Decrypt(input.AsSpan(0, NONCE_BYTES), input.AsSpan(NONCE_BYTES, dataLength), input.AsSpan(NONCE_BYTES + dataLength, TAG_BYTES), plaintext, associatedData);
        }
        catch (CryptographicException ex)
        {
            throw new WebhookSecretUnprotectException("The value cannot be decrypted with this environment's key, or it was changed.", ex);
        }

        return Encoding.UTF8.GetString(plaintext);
    }

    public bool TryUnprotect(string? protectedValue, [NotNullWhen(true)] out string? plaintext)
    {
        plaintext = null;
        if (string.IsNullOrEmpty(protectedValue))
        {
            return false;
        }

        try
        {
            plaintext = Unprotect(protectedValue);
            return true;
        }
        catch (WebhookSecretUnprotectException)
        {
            return false;
        }
    }

    private static byte[] DeriveKey(string material) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(material), KEY_BYTES, hkdfSalt, hkdfInfo);
}
