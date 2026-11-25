namespace Kentico.Xperience.Labs.Webhooks.Admin.Data;

// Enum values are stored by name in text columns (Enum.ToString / Enum.Parse).

/// <summary>
/// How an incoming webhook hands the call to its processor.
/// </summary>
public enum WebhookProcessingMode
{
    /// <summary>
    /// Put on the inbox queue and answer <c>202 Accepted</c>; a background worker runs the processor. Default.
    /// </summary>
    Queued = 0,

    /// <summary>
    /// Run the processor during the request and return its result.
    /// </summary>
    Inline = 1,
}

/// <summary>
/// How an incoming webhook authenticates the sender.
/// </summary>
public enum WebhookAuthType
{
    /// <summary>
    /// Standard Webhooks signature with a timestamp window. Default.
    /// </summary>
    StandardWebhooks = 0,

    /// <summary>
    /// Static API key in a header.
    /// </summary>
    ApiKey = 1,
}

/// <summary>
/// Authentication sent to an outgoing target in addition to the signature.
/// </summary>
public enum WebhookTargetAuthType
{
    /// <summary>
    /// Signature only.
    /// </summary>
    None = 0,

    /// <summary>
    /// <c>Authorization: Bearer &lt;credential&gt;</c>.
    /// </summary>
    Bearer = 1,

    /// <summary>
    /// <c>Authorization: Basic &lt;credential&gt;</c>; the credential is <c>user:password</c>.
    /// </summary>
    Basic = 2,

    /// <summary>
    /// The credential in a custom header.
    /// </summary>
    Header = 3,
}

/// <summary>
/// Delivery order of an outgoing webhook.
/// </summary>
public enum WebhookOrderingMode
{
    /// <summary>
    /// One delivery at a time per webhook, in sequence order. Default.
    /// </summary>
    StrictPerWebhook = 0,

    /// <summary>
    /// Sequence order only among deliveries with the same ordering key (source object).
    /// </summary>
    PerSourceObject = 1,
}

/// <summary>
/// Runtime state of an outgoing webhook.
/// </summary>
public enum OutgoingWebhookState
{
    /// <summary>
    /// Sending.
    /// </summary>
    Active = 0,

    /// <summary>
    /// A delivery failed its last attempt; sending is paused until it is replayed or skipped.
    /// </summary>
    Blocked = 1,
}

/// <summary>
/// State of an outgoing delivery.
/// </summary>
public enum WebhookDeliveryStatus
{
    /// <summary>
    /// Waiting to be sent or retried.
    /// </summary>
    Pending = 0,

    /// <summary>
    /// Claimed by a sender.
    /// </summary>
    Sending = 1,

    /// <summary>
    /// Delivered (2xx response).
    /// </summary>
    Succeeded = 2,

    /// <summary>
    /// Failed its last attempt.
    /// </summary>
    Failed = 3,

    /// <summary>
    /// Skipped by an administrator.
    /// </summary>
    Skipped = 4,

    /// <summary>
    /// Dropped because the webhook was disabled or deleted.
    /// </summary>
    Dropped = 5,
}

/// <summary>
/// Outcome of one call in the call log.
/// </summary>
public enum WebhookCallStatus
{
    /// <summary>
    /// 2xx response.
    /// </summary>
    Succeeded = 0,

    /// <summary>
    /// Error or non-2xx response.
    /// </summary>
    Failed = 1,

    /// <summary>
    /// Incoming call rejected (authentication, size, disabled webhook, processor rejection).
    /// </summary>
    Rejected = 2,

    /// <summary>
    /// Incoming call with an already processed message ID.
    /// </summary>
    Duplicate = 3,

    /// <summary>
    /// Incoming call over the rate limit.
    /// </summary>
    RateLimited = 4,

    /// <summary>
    /// Incoming call being handled: its message ID is claimed, so a duplicate is not processed at the same time.
    /// The row gets its final status when the call ends.
    /// </summary>
    Processing = 5,
}

/// <summary>
/// Direction of a call.
/// </summary>
public enum WebhookCallDirection
{
    /// <summary>
    /// External system called Xperience.
    /// </summary>
    Incoming = 0,

    /// <summary>
    /// Xperience called an external system.
    /// </summary>
    Outgoing = 1,
}

/// <summary>
/// Webhook definition type.
/// </summary>
public enum WebhookKind
{
    /// <summary>
    /// <see cref="IncomingWebhookInfo"/>.
    /// </summary>
    Incoming = 0,

    /// <summary>
    /// <see cref="OutgoingWebhookInfo"/>.
    /// </summary>
    Outgoing = 1,
}

/// <summary>
/// Action recorded in the change history.
/// </summary>
public enum WebhookChangeAction
{
    /// <summary>
    /// Webhook created.
    /// </summary>
    Created = 0,

    /// <summary>
    /// Fields changed.
    /// </summary>
    Updated = 1,

    /// <summary>
    /// Webhook enabled.
    /// </summary>
    Enabled = 2,

    /// <summary>
    /// Webhook disabled.
    /// </summary>
    Disabled = 3,

    /// <summary>
    /// Signing secret, API key, or target credential changed.
    /// </summary>
    SecretRotated = 4,

    /// <summary>
    /// Webhook deleted.
    /// </summary>
    Deleted = 5,
}
