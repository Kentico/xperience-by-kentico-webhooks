using System.Text.RegularExpressions;

using Kentico.Xperience.Labs.Webhooks.Admin.Transport;

using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Labs.Webhooks.Admin;

/// <summary>
/// Validates <see cref="KenticoLabsWebhooksOptions"/> at startup.
/// </summary>
internal sealed partial class KenticoLabsWebhooksOptionsValidator : IValidateOptions<KenticoLabsWebhooksOptions>
{
    // Longest queue suffix is "-outgoing-dead-letter" (21 chars); Azure queue names allow 63.
    internal const int MAX_QUEUE_NAME_PREFIX_LENGTH = 40;
    internal const int MIN_SECRET_ENCRYPTION_KEY_LENGTH = 32;

    // Azure Storage Queues accept visibility delays up to 7 days.
    internal static readonly TimeSpan MaxQueueDelay = TimeSpan.FromDays(7);

    public ValidateOptionsResult Validate(string? name, KenticoLabsWebhooksOptions options)
    {
        var errors = new List<string>();
        string prefix = KenticoLabsWebhooksOptions.SECTION_NAME;

        if (!Enum.IsDefined(options.Transport))
        {
            errors.Add($"{prefix}:{nameof(options.Transport)} '{options.Transport}' is not one of {string.Join(", ", Enum.GetNames<WebhookTransport>())}.");
        }

        if (string.IsNullOrEmpty(options.QueueNamePrefix)
            || options.QueueNamePrefix.Length > MAX_QUEUE_NAME_PREFIX_LENGTH
            || !QueueNamePrefixRegex().IsMatch(options.QueueNamePrefix))
        {
            errors.Add($"{prefix}:{nameof(options.QueueNamePrefix)} must be 1–{MAX_QUEUE_NAME_PREFIX_LENGTH} lowercase letters, digits, and single hyphens, starting with a letter or digit.");
        }

        if (string.IsNullOrEmpty(options.SecretEncryptionKey) || options.SecretEncryptionKey.Length < MIN_SECRET_ENCRYPTION_KEY_LENGTH)
        {
            errors.Add($"{prefix}:{nameof(options.SecretEncryptionKey)} is required and must have at least {MIN_SECRET_ENCRYPTION_KEY_LENGTH} characters (for example a random 32-byte base64 value); use a different key per environment.");
        }

        foreach (string host in options.AllowedTargetHosts ?? [])
        {
            string check = host.StartsWith("*.", StringComparison.Ordinal) ? host[2..] : host;
            if (Uri.CheckHostName(check) == UriHostNameType.Unknown)
            {
                errors.Add($"{prefix}:{nameof(options.AllowedTargetHosts)} entry '{host}' is not a host name.");
            }
        }

        RequirePositive(errors, $"{prefix}:Buffer:{nameof(WebhookBufferOptions.FlushInterval)}", options.Buffer.FlushInterval);
        RequirePositive(errors, $"{prefix}:Buffer:{nameof(WebhookBufferOptions.MaxBatchSize)}", options.Buffer.MaxBatchSize);
        RequirePositive(errors, $"{prefix}:Sender:{nameof(WebhookSenderOptions.MaxConcurrentSends)}", options.Sender.MaxConcurrentSends);
        RequirePositive(errors, $"{prefix}:Sender:{nameof(WebhookSenderOptions.DefaultTimeout)}", options.Sender.DefaultTimeout);
        RequirePositive(errors, $"{prefix}:Sender:{nameof(WebhookSenderOptions.DefaultMaxAttempts)}", options.Sender.DefaultMaxAttempts);
        RequirePositive(errors, $"{prefix}:Sender:{nameof(WebhookSenderOptions.BackoffBase)}", options.Sender.BackoffBase);
        RequirePositive(errors, $"{prefix}:Sender:{nameof(WebhookSenderOptions.BackoffMax)}", options.Sender.BackoffMax);
        if (options.Sender.BackoffMax < options.Sender.BackoffBase)
        {
            errors.Add($"{prefix}:Sender:{nameof(WebhookSenderOptions.BackoffMax)} must not be less than {nameof(WebhookSenderOptions.BackoffBase)}.");
        }
        RequirePositive(errors, $"{prefix}:Sender:{nameof(WebhookSenderOptions.PollInterval)}", options.Sender.PollInterval);
        RequirePositive(errors, $"{prefix}:Sender:{nameof(WebhookSenderOptions.VisibilityTimeout)}", options.Sender.VisibilityTimeout);
        RequirePositive(errors, $"{prefix}:Sender:{nameof(WebhookSenderOptions.ClaimRetryDelay)}", options.Sender.ClaimRetryDelay);
        RequirePositive(errors, $"{prefix}:Sender:{nameof(WebhookSenderOptions.BlockedRecheckDelay)}", options.Sender.BlockedRecheckDelay);
        RequirePositive(errors, $"{prefix}:Sender:{nameof(WebhookSenderOptions.MaxBatchDeliveries)}", options.Sender.MaxBatchDeliveries);
        RequirePositive(errors, $"{prefix}:Sender:{nameof(WebhookSenderOptions.MaxDequeueCount)}", options.Sender.MaxDequeueCount);
        if (options.Sender.BackoffMax > MaxQueueDelay || options.Sender.BlockedRecheckDelay > MaxQueueDelay)
        {
            errors.Add($"{prefix}:Sender:{nameof(WebhookSenderOptions.BackoffMax)} and {nameof(WebhookSenderOptions.BlockedRecheckDelay)} must not exceed 7 days (longest queue visibility delay).");
        }
        RequirePositive(errors, $"{prefix}:Incoming:{nameof(WebhookIncomingOptions.MaxPayloadBytes)}", options.Incoming.MaxPayloadBytes);
        RequirePositive(errors, $"{prefix}:Incoming:{nameof(WebhookIncomingOptions.DefaultRateLimitPerMinute)}", options.Incoming.DefaultRateLimitPerMinute);
        RequirePositive(errors, $"{prefix}:Incoming:{nameof(WebhookIncomingOptions.LargeBodyThresholdBytes)}", options.Incoming.LargeBodyThresholdBytes);
        ValidateIncoming(errors, $"{prefix}:Incoming", options.Incoming);
        RequirePositive(errors, $"{prefix}:{nameof(options.MaxPendingDeliveriesPerWebhook)}", options.MaxPendingDeliveriesPerWebhook);
        RequirePositive(errors, $"{prefix}:{nameof(options.CallLogRetentionDays)}", options.CallLogRetentionDays);
        RequirePositive(errors, $"{prefix}:{nameof(options.ChangeHistoryRetentionDays)}", options.ChangeHistoryRetentionDays);
        RequirePositive(errors, $"{prefix}:{nameof(options.MaxLoggedBodyBytes)}", options.MaxLoggedBodyBytes);
        if (options.SecretRotationWindow < TimeSpan.Zero)
        {
            errors.Add($"{prefix}:{nameof(options.SecretRotationWindow)} must not be negative.");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }

    private static void ValidateIncoming(List<string> errors, string prefix, WebhookIncomingOptions incoming)
    {
        RequirePositive(errors, $"{prefix}:{nameof(WebhookIncomingOptions.TimestampTolerance)}", incoming.TimestampTolerance);
        RequirePositive(errors, $"{prefix}:{nameof(WebhookIncomingOptions.ProcessorTimeout)}", incoming.ProcessorTimeout);
        RequirePositive(errors, $"{prefix}:{nameof(WebhookIncomingOptions.MaxConcurrentProcessing)}", incoming.MaxConcurrentProcessing);
        RequirePositive(errors, $"{prefix}:{nameof(WebhookIncomingOptions.MaxAttempts)}", incoming.MaxAttempts);
        RequirePositive(errors, $"{prefix}:{nameof(WebhookIncomingOptions.BackoffBase)}", incoming.BackoffBase);
        RequirePositive(errors, $"{prefix}:{nameof(WebhookIncomingOptions.BackoffMax)}", incoming.BackoffMax);
        RequirePositive(errors, $"{prefix}:{nameof(WebhookIncomingOptions.PollInterval)}", incoming.PollInterval);
        RequirePositive(errors, $"{prefix}:{nameof(WebhookIncomingOptions.VisibilityTimeout)}", incoming.VisibilityTimeout);
        RequirePositive(errors, $"{prefix}:{nameof(WebhookIncomingOptions.BodyReadTimeout)}", incoming.BodyReadTimeout);
        if (incoming.UnauthenticatedRateLimitPerMinute < 0)
        {
            errors.Add($"{prefix}:{nameof(WebhookIncomingOptions.UnauthenticatedRateLimitPerMinute)} must not be negative.");
        }
        if (incoming.BackoffMax < incoming.BackoffBase)
        {
            errors.Add($"{prefix}:{nameof(WebhookIncomingOptions.BackoffMax)} must not be less than {nameof(WebhookIncomingOptions.BackoffBase)}.");
        }
        if (incoming.BackoffMax > MaxQueueDelay)
        {
            errors.Add($"{prefix}:{nameof(WebhookIncomingOptions.BackoffMax)} must not exceed 7 days (longest queue visibility delay).");
        }
        if (incoming.VisibilityTimeout <= incoming.ProcessorTimeout)
        {
            errors.Add($"{prefix}:{nameof(WebhookIncomingOptions.VisibilityTimeout)} must be longer than {nameof(WebhookIncomingOptions.ProcessorTimeout)}.");
        }
        if (incoming.DeliveryIdHeaders?.Any(string.IsNullOrWhiteSpace) == true)
        {
            errors.Add($"{prefix}:{nameof(WebhookIncomingOptions.DeliveryIdHeaders)} must not contain empty names.");
        }
    }

    private static void RequirePositive(List<string> errors, string key, int value)
    {
        if (value <= 0)
        {
            errors.Add($"{key} must be greater than 0.");
        }
    }

    private static void RequirePositive(List<string> errors, string key, TimeSpan value)
    {
        if (value <= TimeSpan.Zero)
        {
            errors.Add($"{key} must be greater than 0.");
        }
    }

    [GeneratedRegex("^[a-z0-9](?:-?[a-z0-9])*$", RegexOptions.CultureInvariant)]
    private static partial Regex QueueNamePrefixRegex();
}
