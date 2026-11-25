using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Security;

/// <summary>
/// Encrypts values stored in the database (signing secrets, outgoing credentials). Each value is bound to the row and
/// column it is stored in (<see cref="WebhookSecretContext"/>): it decrypts only with the same context.
/// </summary>
public interface IWebhookSecretProtector
{
    /// <summary>
    /// Encrypts <paramref name="plaintext"/> for the column in <paramref name="context"/>. The result starts with a version prefix (<c>v1:</c>).
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="context"/> is not complete (empty object type, GUID, or column).</exception>
    public string Protect(string plaintext, WebhookSecretContext context);

    /// <summary>
    /// Decrypts a value from <see cref="Protect"/> with the same <paramref name="context"/>.
    /// </summary>
    /// <exception cref="WebhookSecretUnprotectException">
    /// The value is malformed, tampered with, was encrypted with another key, or belongs to another row or column.
    /// </exception>
    public string Unprotect(string protectedValue, WebhookSecretContext context);

    /// <summary>
    /// Decrypts a value from <see cref="Protect"/>; <see langword="false"/> when it cannot be decrypted with this environment's
    /// key and <paramref name="context"/>.
    /// </summary>
    public bool TryUnprotect(string? protectedValue, WebhookSecretContext context, [NotNullWhen(true)] out string? plaintext);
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
/// AES-256-GCM with a key derived by HKDF-SHA256 from <c>KenticoLabsWebhooks:SecretEncryptionKey</c> (required, validated at
/// startup). Format: <c>v1:</c> + base64(nonce | ciphertext | tag). Associated data: the version prefix, object type, object
/// GUID, and column name (each length-prefixed), so a value moved to another row or column fails to decrypt.
/// </summary>
internal sealed class WebhookSecretProtector : IWebhookSecretProtector
{
    internal const string VERSION_PREFIX = "v1:";

    private const int KEY_BYTES = 32;
    private const int NONCE_BYTES = 12;
    private const int TAG_BYTES = 16;
    private const string INCOMPLETE_CONTEXT = "The context needs an object type, a non-empty object GUID, and a column name.";

    private static readonly byte[] hkdfInfo = Encoding.UTF8.GetBytes("Kentico.Xperience.Labs.Webhooks/secret-protector/v1");
    private static readonly byte[] hkdfSalt = Encoding.UTF8.GetBytes("Kentico.Xperience.Labs.Webhooks");

    private readonly Lazy<byte[]> key;

    public WebhookSecretProtector(IOptions<KenticoLabsWebhooksOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);

        string? material = options.Value.SecretEncryptionKey;
        key = new Lazy<byte[]>(() =>
        {
            if (string.IsNullOrEmpty(material))
            {
                throw new InvalidOperationException(
                    $"No key to encrypt webhook secrets. Set {KenticoLabsWebhooksOptions.SECTION_NAME}:{nameof(KenticoLabsWebhooksOptions.SecretEncryptionKey)}.");
            }

            return DeriveKey(material);
        });
    }

    public string Protect(string plaintext, WebhookSecretContext context)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        if (!context.IsComplete)
        {
            throw new ArgumentException(INCOMPLETE_CONTEXT, nameof(context));
        }

        byte[] data = Encoding.UTF8.GetBytes(plaintext);
        byte[] output = new byte[NONCE_BYTES + data.Length + TAG_BYTES];
        var nonce = output.AsSpan(0, NONCE_BYTES);
        RandomNumberGenerator.Fill(nonce);

        using var aes = new AesGcm(key.Value, TAG_BYTES);
        aes.Encrypt(nonce, data, output.AsSpan(NONCE_BYTES, data.Length), output.AsSpan(NONCE_BYTES + data.Length, TAG_BYTES), AssociatedData(context));

        return VERSION_PREFIX + Convert.ToBase64String(output);
    }

    public string Unprotect(string protectedValue, WebhookSecretContext context)
    {
        if (string.IsNullOrEmpty(protectedValue) || !protectedValue.StartsWith(VERSION_PREFIX, StringComparison.Ordinal))
        {
            throw new WebhookSecretUnprotectException("The value has no supported version prefix.");
        }

        if (!context.IsComplete)
        {
            throw new WebhookSecretUnprotectException(INCOMPLETE_CONTEXT);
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
            aes.Decrypt(input.AsSpan(0, NONCE_BYTES), input.AsSpan(NONCE_BYTES, dataLength), input.AsSpan(NONCE_BYTES + dataLength, TAG_BYTES), plaintext, AssociatedData(context));
        }
        catch (CryptographicException ex)
        {
            throw new WebhookSecretUnprotectException("The value cannot be decrypted with this environment's key, it was changed, or it belongs to another row or column.", ex);
        }

        return Encoding.UTF8.GetString(plaintext);
    }

    public bool TryUnprotect(string? protectedValue, WebhookSecretContext context, [NotNullWhen(true)] out string? plaintext)
    {
        plaintext = null;
        if (string.IsNullOrEmpty(protectedValue))
        {
            return false;
        }

        try
        {
            plaintext = Unprotect(protectedValue, context);
            return true;
        }
        catch (WebhookSecretUnprotectException)
        {
            return false;
        }
    }

    // Version prefix, object type, GUID ("D" format), and column name, each as a 4-byte big-endian length + UTF-8 bytes.
    internal static byte[] AssociatedData(WebhookSecretContext context)
    {
        byte[][] parts =
        [
            Encoding.UTF8.GetBytes(VERSION_PREFIX),
            Encoding.UTF8.GetBytes(context.ObjectType),
            Encoding.UTF8.GetBytes(context.ObjectGuid.ToString("D")),
            Encoding.UTF8.GetBytes(context.ColumnName),
        ];

        byte[] result = new byte[parts.Sum(p => sizeof(int) + p.Length)];
        int offset = 0;
        foreach (byte[] part in parts)
        {
            BinaryPrimitives.WriteInt32BigEndian(result.AsSpan(offset, sizeof(int)), part.Length);
            offset += sizeof(int);
            part.CopyTo(result, offset);
            offset += part.Length;
        }

        return result;
    }

    private static byte[] DeriveKey(string material) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(material), KEY_BYTES, hkdfSalt, hkdfInfo);
}
