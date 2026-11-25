using CMS.DataEngine;
using CMS.Helpers;

using Kentico.Xperience.Labs.Webhooks.Admin.Data;

using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Security;

/// <summary>
/// Secret a webhook holds.
/// </summary>
internal enum WebhookSecretKind
{
    /// <summary>
    /// Standard Webhooks signing secret (<c>whsec_…</c>), incoming or outgoing.
    /// </summary>
    SigningSecret = 0,

    /// <summary>
    /// Incoming API key (<c>whk_…</c>), stored as a hash.
    /// </summary>
    ApiKey = 1,
}

/// <summary>
/// What the administration shows about a secret: never the value, only whether it is set, its last characters, and dates.
/// </summary>
/// <param name="IsSet">Whether a current value exists.</param>
/// <param name="Hint">Last characters of the current value.</param>
/// <param name="CreatedWhen">When the current value was generated.</param>
/// <param name="PreviousExpiresWhen">When the previous value stops working; <see langword="null"/> when there is none.</param>
/// <param name="CanDecrypt">
/// Whether this environment can decrypt the stored value (signing secrets; always true for hashed API keys). False after a
/// database was restored into an environment with another encryption key: the secret must be generated again.
/// </param>
internal sealed record WebhookSecretState(bool IsSet, string Hint, DateTime? CreatedWhen, DateTime? PreviousExpiresWhen, bool CanDecrypt = true);

/// <summary>
/// A newly generated secret. <see cref="Value"/> is shown once and then discarded.
/// </summary>
internal sealed record GeneratedWebhookSecret(string Value, WebhookSecretState State);

/// <summary>
/// New stored values after a rotation.
/// </summary>
internal sealed record WebhookSecretRotation(string Current, string Previous, DateTime? PreviousExpiresWhen)
{
    /// <summary>
    /// Replaces <paramref name="currentStored"/> with <paramref name="newStored"/>. The old value stays valid as the previous
    /// secret for <paramref name="window"/>; no previous secret when there was none or the window is zero.
    /// </summary>
    public static WebhookSecretRotation Rotate(string? currentStored, string newStored, DateTime now, TimeSpan window) =>
        string.IsNullOrEmpty(currentStored) || window <= TimeSpan.Zero
            ? new WebhookSecretRotation(newStored, string.Empty, null)
            : new WebhookSecretRotation(newStored, currentStored, now + window);
}

/// <summary>
/// Generates and rotates webhook secrets, and stores them encrypted (signing secrets, target credentials) or hashed (API keys).
/// Saving the webhook writes a <see cref="WebhookChangeAction.SecretRotated"/> change history row.
/// </summary>
internal sealed class WebhookSecretManager(
    IInfoProvider<IncomingWebhookInfo> incomingProvider,
    IInfoProvider<OutgoingWebhookInfo> outgoingProvider,
    IWebhookSecretProtector protector,
    IOptions<KenticoLabsWebhooksOptions> options,
    TimeProvider timeProvider)
{
    /// <summary>
    /// Characters of a secret kept as its hint.
    /// </summary>
    public const int HINT_LENGTH = 4;

    /// <summary>
    /// Last <see cref="HINT_LENGTH"/> characters of <paramref name="secret"/>.
    /// </summary>
    public static string Hint(string secret) =>
        string.IsNullOrEmpty(secret) ? string.Empty : secret[Math.Max(0, secret.Length - HINT_LENGTH)..];

    /// <summary>
    /// State of a secret, or <see langword="null"/> when the webhook does not exist.
    /// </summary>
    public WebhookSecretState? GetState(WebhookKind kind, int webhookId, WebhookSecretKind secretKind)
    {
        if (kind == WebhookKind.Incoming)
        {
            var info = incomingProvider.Get(webhookId);
            if (info is null)
            {
                return null;
            }

            return secretKind == WebhookSecretKind.ApiKey
                ? State(info.IncomingWebhookApiKeyHash, info.IncomingWebhookApiKeyHint, info.IncomingWebhookApiKeyCreatedWhen, info.IncomingWebhookApiKeyHashPrevious, info.IncomingWebhookApiKeyPreviousExpiresWhen, context: null)
                : State(info.IncomingWebhookSigningSecret, info.IncomingWebhookSigningSecretHint, info.IncomingWebhookSigningSecretCreatedWhen, info.IncomingWebhookSigningSecretPrevious, info.IncomingWebhookSigningSecretPreviousExpiresWhen, WebhookSecretContext.For(info, nameof(IncomingWebhookInfo.IncomingWebhookSigningSecret)));
        }

        if (secretKind == WebhookSecretKind.ApiKey)
        {
            throw new ArgumentException("Outgoing webhooks have no API key.", nameof(secretKind));
        }

        var outgoing = outgoingProvider.Get(webhookId);
        return outgoing is null
            ? null
            : State(outgoing.OutgoingWebhookSigningSecret, outgoing.OutgoingWebhookSigningSecretHint, outgoing.OutgoingWebhookSigningSecretCreatedWhen, outgoing.OutgoingWebhookSigningSecretPrevious, outgoing.OutgoingWebhookSigningSecretPreviousExpiresWhen, WebhookSecretContext.For(outgoing, nameof(OutgoingWebhookInfo.OutgoingWebhookSigningSecret)));
    }

    /// <summary>
    /// Ends the rotation window now: the previous secret or API key stops working. Returns the new state, or
    /// <see langword="null"/> when the webhook does not exist. Saving writes a <see cref="WebhookChangeAction.SecretRotated"/> row.
    /// </summary>
    public WebhookSecretState? RevokePrevious(WebhookKind kind, int webhookId, WebhookSecretKind secretKind)
    {
        if (kind == WebhookKind.Incoming)
        {
            var info = incomingProvider.Get(webhookId);
            if (info is null)
            {
                return null;
            }

            if (secretKind == WebhookSecretKind.ApiKey)
            {
                info.IncomingWebhookApiKeyHashPrevious = string.Empty;
                info.IncomingWebhookApiKeyPreviousExpiresWhen = DateTimeHelper.ZERO_TIME;
            }
            else
            {
                info.IncomingWebhookSigningSecretPrevious = string.Empty;
                info.IncomingWebhookSigningSecretPreviousExpiresWhen = DateTimeHelper.ZERO_TIME;
            }

            if (info.HasChanged)
            {
                incomingProvider.Set(info);
            }

            return GetState(kind, webhookId, secretKind);
        }

        if (secretKind == WebhookSecretKind.ApiKey)
        {
            throw new ArgumentException("Outgoing webhooks have no API key.", nameof(secretKind));
        }

        var outgoing = outgoingProvider.Get(webhookId);
        if (outgoing is null)
        {
            return null;
        }

        outgoing.OutgoingWebhookSigningSecretPrevious = string.Empty;
        outgoing.OutgoingWebhookSigningSecretPreviousExpiresWhen = DateTimeHelper.ZERO_TIME;
        if (outgoing.HasChanged)
        {
            outgoingProvider.Set(outgoing);
        }

        return GetState(kind, webhookId, secretKind);
    }

    /// <summary>
    /// Generates a new secret and saves the webhook. An existing secret becomes the previous one for
    /// <see cref="KenticoLabsWebhooksOptions.SecretRotationWindow"/>. Returns <see langword="null"/> when the webhook does not exist.
    /// </summary>
    public GeneratedWebhookSecret? Generate(WebhookKind kind, int webhookId, WebhookSecretKind secretKind)
    {
        var now = timeProvider.GetLocalNow().DateTime;
        var window = options.Value.SecretRotationWindow;

        if (kind == WebhookKind.Incoming)
        {
            var info = incomingProvider.Get(webhookId);
            if (info is null)
            {
                return null;
            }

            if (secretKind == WebhookSecretKind.ApiKey)
            {
                string key = ApiKeyHasher.GenerateKey();
                var rotation = WebhookSecretRotation.Rotate(info.IncomingWebhookApiKeyHash, ApiKeyHasher.Hash(key), now, window);
                info.IncomingWebhookApiKeyHash = rotation.Current;
                info.IncomingWebhookApiKeyHashPrevious = rotation.Previous;
                info.IncomingWebhookApiKeyPreviousExpiresWhen = rotation.PreviousExpiresWhen ?? DateTimeHelper.ZERO_TIME;
                info.IncomingWebhookApiKeyHint = Hint(key);
                info.IncomingWebhookApiKeyCreatedWhen = now;
                incomingProvider.Set(info);

                return new GeneratedWebhookSecret(key, new WebhookSecretState(true, info.IncomingWebhookApiKeyHint, now, rotation.PreviousExpiresWhen));
            }

            string secret = StandardWebhooks.GenerateSecret();
            var current = WebhookSecretContext.For(info, nameof(IncomingWebhookInfo.IncomingWebhookSigningSecret));
            var previous = WebhookSecretContext.For(info, nameof(IncomingWebhookInfo.IncomingWebhookSigningSecretPrevious));
            var signing = WebhookSecretRotation.Rotate(MoveToPrevious(info.IncomingWebhookSigningSecret, current, previous), protector.Protect(secret, current), now, window);
            info.IncomingWebhookSigningSecret = signing.Current;
            info.IncomingWebhookSigningSecretPrevious = signing.Previous;
            info.IncomingWebhookSigningSecretPreviousExpiresWhen = signing.PreviousExpiresWhen ?? DateTimeHelper.ZERO_TIME;
            info.IncomingWebhookSigningSecretHint = Hint(secret);
            info.IncomingWebhookSigningSecretCreatedWhen = now;
            incomingProvider.Set(info);

            return new GeneratedWebhookSecret(secret, new WebhookSecretState(true, info.IncomingWebhookSigningSecretHint, now, signing.PreviousExpiresWhen));
        }

        if (secretKind == WebhookSecretKind.ApiKey)
        {
            throw new ArgumentException("Outgoing webhooks have no API key.", nameof(secretKind));
        }

        var outgoing = outgoingProvider.Get(webhookId);
        if (outgoing is null)
        {
            return null;
        }

        string outgoingSecret = StandardWebhooks.GenerateSecret();
        var outgoingCurrent = WebhookSecretContext.For(outgoing, nameof(OutgoingWebhookInfo.OutgoingWebhookSigningSecret));
        var outgoingPrevious = WebhookSecretContext.For(outgoing, nameof(OutgoingWebhookInfo.OutgoingWebhookSigningSecretPrevious));
        var outgoingRotation = WebhookSecretRotation.Rotate(MoveToPrevious(outgoing.OutgoingWebhookSigningSecret, outgoingCurrent, outgoingPrevious), protector.Protect(outgoingSecret, outgoingCurrent), now, window);
        outgoing.OutgoingWebhookSigningSecret = outgoingRotation.Current;
        outgoing.OutgoingWebhookSigningSecretPrevious = outgoingRotation.Previous;
        outgoing.OutgoingWebhookSigningSecretPreviousExpiresWhen = outgoingRotation.PreviousExpiresWhen ?? DateTimeHelper.ZERO_TIME;
        outgoing.OutgoingWebhookSigningSecretHint = Hint(outgoingSecret);
        outgoing.OutgoingWebhookSigningSecretCreatedWhen = now;
        outgoingProvider.Set(outgoing);

        return new GeneratedWebhookSecret(outgoingSecret, new WebhookSecretState(true, outgoing.OutgoingWebhookSigningSecretHint, now, outgoingRotation.PreviousExpiresWhen));
    }

    // The current secret becomes the previous one, re-encrypted for the previous column (each value is bound to its column).
    // A stored secret this environment can't decrypt (another environment's key) can't stay valid as the previous
    // secret: it could never sign or verify, and the sender would fail on it. Regenerating replaces it without a window.
    private string? MoveToPrevious(string? stored, WebhookSecretContext from, WebhookSecretContext to) =>
        !string.IsNullOrEmpty(stored) && protector.TryUnprotect(stored, from, out string? plaintext) ? protector.Protect(plaintext, to) : null;

    /// <summary>
    /// Encrypts and sets the outgoing target credential on <paramref name="info"/> (not saved). An empty value clears it.
    /// </summary>
    public void SetTargetCredential(OutgoingWebhookInfo info, string? credential)
    {
        ArgumentNullException.ThrowIfNull(info);

        if (string.IsNullOrEmpty(credential))
        {
            info.OutgoingWebhookTargetCredential = string.Empty;
            info.OutgoingWebhookTargetCredentialSetWhen = DateTimeHelper.ZERO_TIME;
            return;
        }

        info.OutgoingWebhookTargetCredential = protector.Protect(credential, WebhookSecretContext.For(info, nameof(OutgoingWebhookInfo.OutgoingWebhookTargetCredential)));
        info.OutgoingWebhookTargetCredentialSetWhen = timeProvider.GetLocalNow().DateTime;
    }

    // context: where the current value is encrypted; null for hashed values (API keys).
    private WebhookSecretState State(string current, string hint, DateTime createdWhen, string previous, DateTime previousExpiresWhen, WebhookSecretContext? context)
    {
        var now = timeProvider.GetLocalNow().DateTime;
        DateTime? previousExpires = !string.IsNullOrEmpty(previous) && previousExpiresWhen > now ? previousExpiresWhen : null;
        bool isSet = !string.IsNullOrEmpty(current);

        return new WebhookSecretState(
            isSet,
            hint,
            createdWhen == DateTimeHelper.ZERO_TIME ? null : createdWhen,
            previousExpires,
            context is not { } encrypted || !isSet || protector.TryUnprotect(current, encrypted, out _));
    }
}
