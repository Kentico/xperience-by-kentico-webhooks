using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Kentico.Xperience.Labs.Webhooks.Admin.Data;
using Kentico.Xperience.Labs.Webhooks.Admin.Security;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Incoming.Pipeline;

/// <summary>
/// Result of the authentication check.
/// </summary>
/// <param name="Succeeded">The sender is authenticated.</param>
/// <param name="Error">Why not (for the call log; the sender gets a generic message).</param>
internal sealed record IncomingAuthResult(bool Succeeded, string? Error)
{
    public static readonly IncomingAuthResult Success = new(true, null);

    public static IncomingAuthResult Fail(string error) => new(false, error);
}

/// <summary>
/// The pure checks of an incoming call: authentication, IP allowlist, message ID, result mapping.
/// </summary>
internal static class IncomingWebhookChecks
{
    /// <summary>
    /// Longest stored message ID (call log column). Longer sender IDs are replaced by their SHA-256 hash.
    /// </summary>
    public const int MAX_MESSAGE_ID_LENGTH = 100;

    public const string JSON_CONTENT_TYPE = "application/json";

    /// <summary>
    /// Standard Webhooks signature (all active secrets, timestamp window) or API key header (all active hashes).
    /// </summary>
    public static IncomingAuthResult Authenticate(
        IncomingWebhookDefinition webhook,
        IReadOnlyDictionary<string, string> headers,
        ReadOnlySpan<byte> body,
        DateTimeOffset now,
        DateTime localNow,
        TimeSpan tolerance)
    {
        ArgumentNullException.ThrowIfNull(webhook);
        ArgumentNullException.ThrowIfNull(headers);

        if (webhook.AuthType == WebhookAuthType.ApiKey)
        {
            var hashes = webhook.ActiveApiKeyHashes(localNow);
            if (hashes.Count == 0)
            {
                return IncomingAuthResult.Fail("The webhook has no API key. Generate one on its Authentication tab.");
            }
            if (!headers.TryGetValue(webhook.ApiKeyHeaderName, out string? key) || string.IsNullOrWhiteSpace(key))
            {
                return IncomingAuthResult.Fail($"The {webhook.ApiKeyHeaderName} header is missing.");
            }

            return ApiKeyHasher.VerifyAny(key.Trim(), hashes)
                ? IncomingAuthResult.Success
                : IncomingAuthResult.Fail($"The {webhook.ApiKeyHeaderName} header does not match the webhook's API key.");
        }

        var secrets = webhook.ActiveSigningSecrets(localNow);
        if (secrets.Count == 0)
        {
            return NoSigningSecret(webhook);
        }

        return ToAuthResult(StandardWebhooks.Verify(headers, body, secrets, now, tolerance), tolerance);
    }

    /// <summary>
    /// The checks that need no body, run before it is read. API key webhooks are fully authenticated here; Standard
    /// Webhooks: a signing secret is set, <c>webhook-id</c>, <c>webhook-timestamp</c>, and <c>webhook-signature</c> are
    /// present, and the timestamp is in the window (the signature is verified by <see cref="Authenticate"/> after the read).
    /// </summary>
    public static IncomingAuthResult CheckHeaders(
        IncomingWebhookDefinition webhook,
        IReadOnlyDictionary<string, string> headers,
        DateTimeOffset now,
        DateTime localNow,
        TimeSpan tolerance)
    {
        ArgumentNullException.ThrowIfNull(webhook);
        ArgumentNullException.ThrowIfNull(headers);

        if (webhook.AuthType == WebhookAuthType.ApiKey)
        {
            return Authenticate(webhook, headers, [], now, localNow, tolerance);
        }
        if (webhook.ActiveSigningSecrets(localNow).Count == 0)
        {
            return NoSigningSecret(webhook);
        }

        string? id = headers.GetValueOrDefault(StandardWebhooks.HEADER_ID);
        string? timestamp = headers.GetValueOrDefault(StandardWebhooks.HEADER_TIMESTAMP);
        string? signature = headers.GetValueOrDefault(StandardWebhooks.HEADER_SIGNATURE);
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(timestamp) || string.IsNullOrWhiteSpace(signature))
        {
            return ToAuthResult(StandardWebhooksVerificationResult.MissingHeaders, tolerance);
        }
        if (!long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out long seconds))
        {
            return ToAuthResult(StandardWebhooksVerificationResult.InvalidTimestamp, tolerance);
        }

        // Same window as StandardWebhooks.Verify.
        long window = (long)tolerance.TotalSeconds;
        long current = now.ToUnixTimeSeconds();
        if (seconds < current - window)
        {
            return ToAuthResult(StandardWebhooksVerificationResult.TimestampTooOld, tolerance);
        }

        return seconds > current + window
            ? ToAuthResult(StandardWebhooksVerificationResult.TimestampTooNew, tolerance)
            : IncomingAuthResult.Success;
    }

    /// <summary>
    /// Headers given to processors (inline and queued): without <c>Authorization</c>, <c>Proxy-Authorization</c>,
    /// <c>Cookie</c>, and (API key webhooks) the API key header.
    /// </summary>
    public static Dictionary<string, string> ProcessorHeaders(IReadOnlyDictionary<string, string> headers, IncomingWebhookDefinition webhook)
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(webhook);

        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in headers)
        {
            bool dropped = DroppedProcessorHeaders.Contains(name, StringComparer.OrdinalIgnoreCase)
                || (webhook.AuthType == WebhookAuthType.ApiKey && string.Equals(name, webhook.ApiKeyHeaderName, StringComparison.OrdinalIgnoreCase));
            if (!dropped)
            {
                result[name] = value;
            }
        }

        return result;
    }

    /// <summary>
    /// Credential headers processors do not get.
    /// </summary>
    internal static readonly string[] DroppedProcessorHeaders = ["Authorization", "Proxy-Authorization", "Cookie"];

    private static IncomingAuthResult NoSigningSecret(IncomingWebhookDefinition webhook) =>
        IncomingAuthResult.Fail(webhook.SigningSecretUndecryptable
            ? "The signing secret cannot be decrypted in this environment. Generate a new one on the webhook's Authentication tab."
            : "The webhook has no signing secret. Generate one on its Authentication tab.");

    private static IncomingAuthResult ToAuthResult(StandardWebhooksVerificationResult result, TimeSpan tolerance) => result switch
    {
        StandardWebhooksVerificationResult.Valid => IncomingAuthResult.Success,
        StandardWebhooksVerificationResult.MissingHeaders => IncomingAuthResult.Fail("The webhook-id, webhook-timestamp, or webhook-signature header is missing."),
        StandardWebhooksVerificationResult.InvalidTimestamp => IncomingAuthResult.Fail("The webhook-timestamp header is not a Unix timestamp in seconds."),
        StandardWebhooksVerificationResult.TimestampTooOld => IncomingAuthResult.Fail($"The webhook-timestamp is older than the allowed {tolerance.TotalMinutes:0.#} minutes (replay protection)."),
        StandardWebhooksVerificationResult.TimestampTooNew => IncomingAuthResult.Fail($"The webhook-timestamp is more than {tolerance.TotalMinutes:0.#} minutes in the future."),
        StandardWebhooksVerificationResult.InvalidSignature or _ => IncomingAuthResult.Fail("No webhook-signature matches the webhook's signing secrets."),
    };

    /// <summary>
    /// Whether the client address passes the allowlist. An empty list allows all; an invalid stored list refuses all.
    /// </summary>
    public static bool IsAddressAllowed(IncomingWebhookDefinition webhook, IPAddress? address)
    {
        ArgumentNullException.ThrowIfNull(webhook);

        if (webhook.IpAllowlist is not { } allowlist)
        {
            return false;
        }
        if (allowlist.IsEmpty)
        {
            return true;
        }

        return address is not null && allowlist.Allows(address);
    }

    /// <summary>
    /// The message ID used for duplicate detection: <c>webhook-id</c>, or (API key webhooks) the first configured
    /// delivery ID header present. <see langword="null"/> when the sender gives none.
    /// </summary>
    public static string? ResolveMessageId(WebhookAuthType authType, IReadOnlyDictionary<string, string> headers, IEnumerable<string>? deliveryIdHeaders)
    {
        ArgumentNullException.ThrowIfNull(headers);

        if (headers.TryGetValue(StandardWebhooks.HEADER_ID, out string? id) && !string.IsNullOrWhiteSpace(id))
        {
            return Normalize(id);
        }
        if (authType != WebhookAuthType.ApiKey)
        {
            return null;
        }

        foreach (string header in deliveryIdHeaders ?? [])
        {
            if (headers.TryGetValue(header, out string? value) && !string.IsNullOrWhiteSpace(value))
            {
                return Normalize(value);
            }
        }

        return null;
    }

    /// <summary>
    /// The <c>webhook-timestamp</c> header, or <paramref name="receivedWhen"/>.
    /// </summary>
    public static DateTimeOffset ResolveTimestamp(IReadOnlyDictionary<string, string> headers, DateTimeOffset receivedWhen) =>
        headers.TryGetValue(StandardWebhooks.HEADER_TIMESTAMP, out string? value)
        && long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out long seconds)
        && seconds is > 0 and < 253_402_300_800
            ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : receivedWhen;

    /// <summary>
    /// Inline mode: the HTTP response and call log status for a processing outcome.
    /// </summary>
    public static IncomingInlineOutcome MapInlineOutcome(IncomingProcessingOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);

        switch (outcome.Kind)
        {
            case IncomingProcessingOutcomeKind.Success:
                var success = outcome.Result!;
                return new(new IncomingWebhookResponse(success.StatusCode, success.Body, success.ContentType), WebhookCallStatus.Succeeded, null);
            case IncomingProcessingOutcomeKind.Rejected:
                var rejected = outcome.Result!;
                return new(ErrorResponse(rejected.StatusCode, rejected.Reason ?? "Rejected."), WebhookCallStatus.Rejected, rejected.Reason);
            case IncomingProcessingOutcomeKind.RetryLater:
                return new(ErrorResponse(503, "Processing failed temporarily. Retry later.") with { RetryAfter = outcome.Result?.RetryDelay }, WebhookCallStatus.Failed, outcome.Error);
            case IncomingProcessingOutcomeKind.TimedOut:
                return new(ErrorResponse(503, "Processing timed out. Retry later."), WebhookCallStatus.Failed, outcome.Error);
            case IncomingProcessingOutcomeKind.Failed:
            default:
                // No exception details for the sender; they are in the call log and event log.
                return new(ErrorResponse(500, "Processing failed."), WebhookCallStatus.Failed, outcome.Error);
        }
    }

    public static IncomingWebhookResponse ErrorResponse(int statusCode, string message) =>
        new(statusCode, JsonSerializer.Serialize(new { error = message }), JSON_CONTENT_TYPE);

    public static IncomingWebhookResponse AcceptedResponse(string messageId) =>
        new(202, JsonSerializer.Serialize(new { messageId }), JSON_CONTENT_TYPE);

    public static IncomingWebhookResponse DuplicateResponse(string messageId) =>
        new(200, JsonSerializer.Serialize(new { messageId, duplicate = true }), JSON_CONTENT_TYPE);

    private static string Normalize(string id)
    {
        string trimmed = id.Trim();
        return trimmed.Length <= MAX_MESSAGE_ID_LENGTH
            ? trimmed
            : "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(trimmed)));
    }
}

/// <summary>
/// Inline mode: the response to send and the call log status and error.
/// </summary>
internal sealed record IncomingInlineOutcome(IncomingWebhookResponse Response, WebhookCallStatus Status, string? Error);
