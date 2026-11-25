using Kentico.Xperience.Labs.Webhooks.Admin.Transport;

namespace Kentico.Xperience.Labs.Webhooks.Admin;

/// <summary>
/// Options of the webhooks library. Bound from the <c>KenticoLabsWebhooks</c> configuration section,
/// then changed by the callback passed to <c>AddKenticoLabsWebhooks</c>. Validated at startup.
/// </summary>
/// <remarks>
/// Collection properties are <see langword="null"/> until configured; a <see langword="null"/> collection
/// gets its default value (see the <c>Default*</c> fields) after configuration. Configured values replace the defaults.
/// </remarks>
public sealed class KenticoLabsWebhooksOptions
{
    /// <summary>
    /// Name of the configuration section the options are bound from.
    /// </summary>
    public const string SECTION_NAME = "KenticoLabsWebhooks";

    /// <summary>
    /// Default value of <see cref="QueueNamePrefix"/>.
    /// </summary>
    public const string DEFAULT_QUEUE_NAME_PREFIX = "kentico-labs-webhooks";

    /// <summary>
    /// Default value of <see cref="AllowedObjectTypes"/>.
    /// </summary>
    public static readonly IReadOnlyList<string> DefaultAllowedObjectTypes = ["om.contact", "om.contactgroupmember"];

    /// <summary>
    /// Durable queue used for outgoing deliveries and queued incoming calls. Default <see cref="WebhookTransport.Auto"/>.
    /// </summary>
    public WebhookTransport Transport { get; set; } = WebhookTransport.Auto;

    /// <summary>
    /// Prefix of queue and blob container names. Lowercase letters, digits and single hyphens, at most 40 characters.
    /// </summary>
    public string QueueNamePrefix { get; set; } = DEFAULT_QUEUE_NAME_PREFIX;

    /// <summary>
    /// Key material used to encrypt signing secrets and outgoing credentials. Required, at least 32 characters; startup
    /// fails without it. Use a different key per environment and keep it out of source control.
    /// </summary>
    public string? SecretEncryptionKey { get; set; }

    /// <summary>
    /// Name of the environment stored on a webhook when it is enabled. A webhook enabled in another environment
    /// is treated as disabled. Default <c>IHostEnvironment.EnvironmentName</c>.
    /// </summary>
    public string? EnvironmentName { get; set; }

    /// <summary>
    /// Allows http targets and loopback or private network addresses for outgoing webhooks. Local development only.
    /// </summary>
    public bool AllowInsecureTargets { get; set; }

    /// <summary>
    /// Optional allowlist of outgoing target hosts. Entries are host names, or <c>*.example.com</c> for subdomains.
    /// Empty allows every public host.
    /// </summary>
    public IList<string>? AllowedTargetHosts { get; set; }

    /// <summary>
    /// Object types outgoing webhooks may subscribe to. Default <see cref="DefaultAllowedObjectTypes"/>.
    /// </summary>
    public IList<string>? AllowedObjectTypes { get; set; }

    /// <summary>
    /// In-memory buffer that collects outgoing deliveries before they are written to the database.
    /// </summary>
    public WebhookBufferOptions Buffer { get; set; } = new();

    /// <summary>
    /// Background sender of outgoing deliveries.
    /// </summary>
    public WebhookSenderOptions Sender { get; set; } = new();

    /// <summary>
    /// Incoming webhook endpoint.
    /// </summary>
    public WebhookIncomingOptions Incoming { get; set; } = new();

    /// <summary>
    /// Most unfinished (pending, sending, or failed) deliveries one outgoing webhook may have. New events for a webhook at
    /// the limit are dropped and a warning is written to the event log. Default 10,000.
    /// </summary>
    public int MaxPendingDeliveriesPerWebhook { get; set; } = 10_000;

    /// <summary>
    /// Days call log rows are kept. Pending deliveries of a Blocked webhook older than this are deleted too. Default 30.
    /// </summary>
    public int CallLogRetentionDays { get; set; } = 30;

    /// <summary>
    /// Days change history rows are kept. Default 365.
    /// </summary>
    public int ChangeHistoryRetentionDays { get; set; } = 365;

    /// <summary>
    /// How long the previous signing secret or API key stays valid after a rotation. Default 24 hours.
    /// </summary>
    public TimeSpan SecretRotationWindow { get; set; } = TimeSpan.FromHours(24);

    /// <summary>
    /// Bodies longer than this are truncated in the call log. Default 16 KB. Credential headers are always redacted;
    /// to change or clear other stored data, handle <c>CallLogInfo.TYPEINFO.Events.Insert.Before</c> and <c>Update.Before</c>.
    /// </summary>
    public int MaxLoggedBodyBytes { get; set; } = 16 * 1024;
}

/// <summary>
/// Options of the in-memory buffer of outgoing deliveries.
/// </summary>
public sealed class WebhookBufferOptions
{
    /// <summary>
    /// How often the buffer is written to the database. Default 1 second.
    /// </summary>
    public TimeSpan FlushInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Most deliveries written in one flush. Default 500.
    /// </summary>
    public int MaxBatchSize { get; set; } = 500;
}

/// <summary>
/// Options of the background sender of outgoing deliveries.
/// </summary>
public sealed class WebhookSenderOptions
{
    /// <summary>
    /// Most requests one instance sends at the same time. Default 8.
    /// </summary>
    public int MaxConcurrentSends { get; set; } = 8;

    /// <summary>
    /// Request timeout when the webhook sets none. Default 10 seconds.
    /// </summary>
    public TimeSpan DefaultTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Attempts per delivery when the webhook sets none. Default 8.
    /// </summary>
    public int DefaultMaxAttempts { get; set; } = 8;

    /// <summary>
    /// Delay before the first retry; doubles with each attempt. Default 5 seconds.
    /// </summary>
    public TimeSpan BackoffBase { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Longest delay between retries. Default 1 hour.
    /// </summary>
    public TimeSpan BackoffMax { get; set; } = TimeSpan.FromHours(1);

    /// <summary>
    /// Whether this instance runs the background sender. Turn it off on instances that only raise events. Default true.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Wait between queue polls when the queue is empty. Default 1 second.
    /// </summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How long a received queue message stays hidden from other instances while it is handled. Default 2 minutes.
    /// </summary>
    public TimeSpan VisibilityTimeout { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Wait before a message whose delivery must wait for an older delivery is received again. Default 2 seconds.
    /// </summary>
    public TimeSpan ClaimRetryDelay { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Wait before a message of a Blocked webhook is checked again. Default 1 minute.
    /// </summary>
    public TimeSpan BlockedRecheckDelay { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Most deliveries sent in one request when the webhook sends in batches. Default 50.
    /// </summary>
    public int MaxBatchDeliveries { get; set; } = 50;

    /// <summary>
    /// A message whose handling fails with an unexpected error this many times moves to the dead-letter queue. Default 10.
    /// </summary>
    public int MaxDequeueCount { get; set; } = 10;
}

/// <summary>
/// Options of the incoming webhook endpoint.
/// </summary>
public sealed class WebhookIncomingOptions
{
    /// <summary>
    /// Largest accepted request body when the webhook sets none. Default 1 MB.
    /// </summary>
    public int MaxPayloadBytes { get; set; } = 1024 * 1024;

    /// <summary>
    /// Requests per minute per webhook when the webhook sets none. Default 600. Counts authenticated calls only.
    /// </summary>
    public int DefaultRateLimitPerMinute { get; set; } = 600;

    /// <summary>
    /// Calls per minute per client address (<c>HttpContext.Connection.RemoteIpAddress</c>; IPv6 per /64) whose
    /// Standard Webhooks signature is not verified yet. A call counts when its body read starts and is given back when the
    /// signature is valid, so only failed and in-progress calls use the budget. Per instance. 0 turns it off. Default 120.
    /// </summary>
    public int UnauthenticatedRateLimitPerMinute { get; set; } = 120;

    /// <summary>
    /// Longest time for reading a request body; slower calls get <c>408</c>. Default 30 seconds.
    /// </summary>
    public TimeSpan BodyReadTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Default value of <see cref="DeliveryIdHeaders"/>.
    /// </summary>
    public static readonly IReadOnlyList<string> DefaultDeliveryIdHeaders = ["X-Request-Id", "Idempotency-Key"];

    /// <summary>
    /// Queued bodies larger than this are stored outside the queue message (Azure transport: in the blob container
    /// <c>{prefix}-incoming</c>). The database transport always keeps the body in the queue row. Default 48 KB.
    /// </summary>
    public int LargeBodyThresholdBytes { get; set; } = 48 * 1024;

    /// <summary>
    /// Allowed difference between the <c>webhook-timestamp</c> header and the server time, in both directions. Default 5 minutes.
    /// </summary>
    public TimeSpan TimestampTolerance { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// API key webhooks: headers that carry the sender's own delivery ID, checked in order after <c>webhook-id</c>.
    /// The first one present is the message ID used for duplicate detection; without one every call is processed.
    /// Default <see cref="DefaultDeliveryIdHeaders"/>.
    /// </summary>
    public IList<string>? DeliveryIdHeaders { get; set; }

    /// <summary>
    /// Longest time a processor may run for one call (inline and queued). Default 30 seconds.
    /// </summary>
    public TimeSpan ProcessorTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Whether this instance runs the background worker of queued calls. Default true.
    /// </summary>
    public bool WorkerEnabled { get; set; } = true;

    /// <summary>
    /// Most queued calls one instance processes at the same time. Default 4.
    /// </summary>
    public int MaxConcurrentProcessing { get; set; } = 4;

    /// <summary>
    /// Processing attempts of a queued call (processor asked to retry later, failed, or timed out) before it moves
    /// to the dead-letter queue. Default 5.
    /// </summary>
    public int MaxAttempts { get; set; } = 5;

    /// <summary>
    /// Delay before the first retry of a queued call; doubles with each attempt. Default 10 seconds.
    /// </summary>
    public TimeSpan BackoffBase { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Longest delay between retries of a queued call. Default 10 minutes.
    /// </summary>
    public TimeSpan BackoffMax { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Wait between queue polls when the inbox is empty. Default 1 second.
    /// </summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How long a received queued call stays hidden from other instances while it is processed. Must be longer than
    /// <see cref="ProcessorTimeout"/>. Default 2 minutes.
    /// </summary>
    public TimeSpan VisibilityTimeout { get; set; } = TimeSpan.FromMinutes(2);
}
