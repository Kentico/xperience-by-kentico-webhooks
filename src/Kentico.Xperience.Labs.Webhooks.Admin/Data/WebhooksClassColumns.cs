using CMS.DataEngine;

namespace Kentico.Xperience.Labs.Webhooks.Admin.Data;

/// <summary>
/// Columns of the six classes, in the order the installer adds them (the ID column comes first). The single source
/// of the data model: the installer creates the columns from this list, and the Xperience code generator creates the
/// <c>*Info.generated.cs</c> classes from the class definitions the installer saved (see "Add a column to a webhook class"
/// in <c>docs/Contributing-Setup.md</c>).
/// </summary>
/// <remarks>
/// New columns must allow NULL or have a default: tables may already hold rows. Descriptions become the doc comments of
/// the generated properties (no trailing period, no XML characters).
/// </remarks>
internal static class WebhooksClassColumns
{
    public static readonly WebhookColumn[] IncomingWebhook =
    [
        new("IncomingWebhookGUID", FieldDataType.Guid, 0, true, null, "Incoming webhook GUID. Part of the endpoint URL"),
        new("IncomingWebhookName", FieldDataType.Text, 200, true, null, "Display name"),
        new("IncomingWebhookCodeName", FieldDataType.Text, 100, true, null, "Code name (unique)"),
        new("IncomingWebhookDescription", FieldDataType.LongText, 0, false, null, "Description"),
        new("IncomingWebhookEnabled", FieldDataType.Boolean, 0, true, "false", "Whether the webhook accepts calls (in the enabled environment only)"),
        new("IncomingWebhookEnabledEnvironment", FieldDataType.Text, 100, false, null, "Environment the webhook was enabled in. In another environment it is treated as disabled"),
        new("IncomingWebhookProcessorCodeName", FieldDataType.Text, 200, true, null, "Code name of the registered processor"),
        new("IncomingWebhookProcessingMode", FieldDataType.Text, 20, true, "Queued", "WebhookProcessingMode name"),
        new("IncomingWebhookAuthType", FieldDataType.Text, 30, true, "StandardWebhooks", "WebhookAuthType name"),
        new("IncomingWebhookSigningSecret", FieldDataType.Text, 1000, false, null, "Current signing secret, encrypted with IWebhookSecretProtector"),
        new("IncomingWebhookSigningSecretPrevious", FieldDataType.Text, 1000, false, null, "Previous signing secret during rotation, encrypted"),
        new("IncomingWebhookSigningSecretPreviousExpiresWhen", FieldDataType.DateTime, 0, false, null, "When the previous signing secret stops being accepted"),
        new("IncomingWebhookApiKeyHash", FieldDataType.Text, 200, false, null, "Hash of the current API key (ApiKeyHasher.Hash)"),
        new("IncomingWebhookApiKeyHashPrevious", FieldDataType.Text, 200, false, null, "Hash of the previous API key during rotation"),
        new("IncomingWebhookApiKeyPreviousExpiresWhen", FieldDataType.DateTime, 0, false, null, "When the previous API key stops being accepted"),
        new("IncomingWebhookSigningSecretHint", FieldDataType.Text, 20, false, null, "Last characters of the current signing secret, shown in the administration"),
        new("IncomingWebhookSigningSecretCreatedWhen", FieldDataType.DateTime, 0, false, null, "When the current signing secret was generated"),
        new("IncomingWebhookApiKeyHint", FieldDataType.Text, 20, false, null, "Last characters of the current API key, shown in the administration"),
        new("IncomingWebhookApiKeyCreatedWhen", FieldDataType.DateTime, 0, false, null, "When the current API key was generated"),
        new("IncomingWebhookApiKeyHeaderName", FieldDataType.Text, 100, false, null, "Header that carries the API key. X-Api-Key when empty"),
        new("IncomingWebhookIpAllowlist", FieldDataType.LongText, 0, false, null, "Allowed client IP addresses or CIDR ranges, one per line. Empty allows all"),
        new("IncomingWebhookRateLimitPerMinute", FieldDataType.Integer, 0, false, null, "Requests per minute. 0 uses the configured default"),
        new("IncomingWebhookMaxPayloadBytes", FieldDataType.Integer, 0, false, null, "Largest accepted body in bytes. 0 uses the configured default"),
        new("IncomingWebhookSettingsJson", FieldDataType.LongText, 0, false, null, "Processor settings JSON"),
        new("IncomingWebhookLastCallWhen", FieldDataType.DateTime, 0, false, null, "When the last call was received"),
        new("IncomingWebhookLastCallStatus", FieldDataType.Text, 20, false, null, "WebhookCallStatus name of the last call"),
        new("IncomingWebhookCreatedByUserID", FieldDataType.Integer, 0, false, null, "User who created the webhook"),
        new("IncomingWebhookCreatedWhen", FieldDataType.DateTime, 0, true, null, "When the webhook was created"),
        new("IncomingWebhookLastModifiedByUserID", FieldDataType.Integer, 0, false, null, "User who last changed the webhook"),
        new("IncomingWebhookLastModified", FieldDataType.DateTime, 0, true, null, "When the webhook was last changed (object time stamp)"),
    ];

    public static readonly WebhookColumn[] OutgoingWebhook =
    [
        new("OutgoingWebhookGUID", FieldDataType.Guid, 0, true, null, "Outgoing webhook GUID"),
        new("OutgoingWebhookName", FieldDataType.Text, 200, true, null, "Display name"),
        new("OutgoingWebhookCodeName", FieldDataType.Text, 100, true, null, "Code name (unique)"),
        new("OutgoingWebhookDescription", FieldDataType.LongText, 0, false, null, "Description"),
        new("OutgoingWebhookEnabled", FieldDataType.Boolean, 0, true, "false", "Whether the webhook sends events (in the enabled environment only)"),
        new("OutgoingWebhookEnabledEnvironment", FieldDataType.Text, 100, false, null, "Environment the webhook was enabled in. In another environment it is treated as disabled"),
        new("OutgoingWebhookTargetUrl", FieldDataType.Text, 2000, true, null, "Target URL"),
        new("OutgoingWebhookEventTypes", FieldDataType.LongText, 0, false, null, "Subscribed event types, JSON array of event type names (for example content.published or custom.order-shipped)"),
        new("OutgoingWebhookContentTypes", FieldDataType.LongText, 0, false, null, "Content type filter, JSON array of code names. Empty matches all"),
        new("OutgoingWebhookChannels", FieldDataType.LongText, 0, false, null, "Channel filter, JSON array of code names. Empty matches all"),
        new("OutgoingWebhookWorkspaces", FieldDataType.LongText, 0, false, null, "Workspace filter, JSON array of code names. Empty matches all"),
        new("OutgoingWebhookObjectTypes", FieldDataType.LongText, 0, false, null, "Object type filter, JSON array of object types"),
        new("OutgoingWebhookForms", FieldDataType.LongText, 0, false, null, "Form filter, JSON array of form code names. Empty matches all"),
        new("OutgoingWebhookTransformerCodeName", FieldDataType.Text, 200, true, "kentico.passthrough", "Code name of the registered transformer"),
        new("OutgoingWebhookSettingsJson", FieldDataType.LongText, 0, false, null, "Transformer settings JSON"),
        new("OutgoingWebhookSigningSecret", FieldDataType.Text, 1000, false, null, "Current signing secret, encrypted with IWebhookSecretProtector"),
        new("OutgoingWebhookSigningSecretPrevious", FieldDataType.Text, 1000, false, null, "Previous signing secret during rotation, encrypted. Requests are signed with both"),
        new("OutgoingWebhookSigningSecretPreviousExpiresWhen", FieldDataType.DateTime, 0, false, null, "When the previous signing secret stops being used"),
        new("OutgoingWebhookTargetAuthType", FieldDataType.Text, 20, true, "None", "WebhookTargetAuthType name"),
        new("OutgoingWebhookTargetAuthHeaderName", FieldDataType.Text, 100, false, null, "Header name for WebhookTargetAuthType.Header"),
        new("OutgoingWebhookTargetCredential", FieldDataType.Text, 2000, false, null, "Target credential, encrypted"),
        new("OutgoingWebhookSigningSecretHint", FieldDataType.Text, 20, false, null, "Last characters of the current signing secret, shown in the administration"),
        new("OutgoingWebhookSigningSecretCreatedWhen", FieldDataType.DateTime, 0, false, null, "When the current signing secret was generated"),
        new("OutgoingWebhookTargetCredentialSetWhen", FieldDataType.DateTime, 0, false, null, "When the target credential was last set"),
        new("OutgoingWebhookOrderingMode", FieldDataType.Text, 30, true, "StrictPerWebhook", "WebhookOrderingMode name"),
        new("OutgoingWebhookMaxAttempts", FieldDataType.Integer, 0, false, null, "Attempts per delivery. 0 uses the configured default"),
        new("OutgoingWebhookTimeoutSeconds", FieldDataType.Integer, 0, false, null, "Request timeout in seconds. 0 uses the configured default"),
        new("OutgoingWebhookBatchingEnabled", FieldDataType.Boolean, 0, true, "true", "Whether ready deliveries are sent together when the transformer supports batching"),
        new("OutgoingWebhookStatus", FieldDataType.Text, 20, true, "Active", "OutgoingWebhookState name"),
        new("OutgoingWebhookBlockedDeliveryID", FieldDataType.Integer, 0, false, null, "Delivery that blocked the webhook"),
        new("OutgoingWebhookNotifyUserGuids", FieldDataType.LongText, 0, false, null, "Users notified when the webhook is blocked, JSON array of user GUIDs"),
        new("OutgoingWebhookNextSequenceNumber", FieldDataType.LongInteger, 0, true, "1", "Next delivery sequence number"),
        new("OutgoingWebhookFailureCount", FieldDataType.Integer, 0, true, "0", "Consecutive failed attempts"),
        new("OutgoingWebhookLastDeliveryWhen", FieldDataType.DateTime, 0, false, null, "When the last delivery attempt finished"),
        new("OutgoingWebhookLastDeliveryStatus", FieldDataType.Text, 20, false, null, "WebhookCallStatus name of the last delivery attempt"),
        new("OutgoingWebhookCreatedByUserID", FieldDataType.Integer, 0, false, null, "User who created the webhook"),
        new("OutgoingWebhookCreatedWhen", FieldDataType.DateTime, 0, true, null, "When the webhook was created"),
        new("OutgoingWebhookLastModifiedByUserID", FieldDataType.Integer, 0, false, null, "User who last changed the webhook"),
        new("OutgoingWebhookLastModified", FieldDataType.DateTime, 0, true, null, "When the webhook was last changed (object time stamp)"),
    ];

    public static readonly WebhookColumn[] Delivery =
    [
        new("DeliveryGUID", FieldDataType.Guid, 0, true, null, "Delivery GUID"),
        new("DeliveryOutgoingWebhookID", FieldDataType.Integer, 0, true, null, "Outgoing webhook ID"),
        new("DeliveryMessageID", FieldDataType.Text, 100, true, null, "Standard Webhooks message ID (webhook-id)"),
        new("DeliveryEventType", FieldDataType.Text, 200, true, null, "Event type"),
        new("DeliveryEnvelopeJson", FieldDataType.LongText, 0, true, null, "Envelope JSON (WebhookEnvelope.ToStorageJson)"),
        new("DeliverySequenceNumber", FieldDataType.LongInteger, 0, true, null, "Per-webhook sequence number"),
        new("DeliveryOrderingKey", FieldDataType.Text, 200, false, null, "Ordering key (source object)"),
        new("DeliveryStatus", FieldDataType.Text, 20, true, "Pending", "WebhookDeliveryStatus name"),
        new("DeliveryAttemptCount", FieldDataType.Integer, 0, true, "0", "Attempts made"),
        new("DeliveryNextAttemptWhen", FieldDataType.DateTime, 0, false, null, "When the next attempt may start"),
        new("DeliveryClaimedBy", FieldDataType.Text, 200, false, null, "Sender instance that claimed the delivery"),
        new("DeliveryClaimedUntil", FieldDataType.DateTime, 0, false, null, "When the claim expires"),
        new("DeliveryLastError", FieldDataType.LongText, 0, false, null, "Last error message"),
        new("DeliveryLastStatusCode", FieldDataType.Integer, 0, false, null, "Last HTTP status code"),
        new("DeliveryCreatedWhen", FieldDataType.DateTime, 0, true, null, "When the delivery was created"),
        new("DeliveryCompletedWhen", FieldDataType.DateTime, 0, false, null, "When the delivery succeeded, failed, or was skipped or dropped"),
    ];

    public static readonly WebhookColumn[] CallLog =
    [
        new("CallLogGUID", FieldDataType.Guid, 0, true, null, "Call log GUID"),
        new("CallLogDirection", FieldDataType.Text, 10, true, null, "WebhookCallDirection name"),
        new("CallLogWebhookID", FieldDataType.Integer, 0, true, null, "Incoming or outgoing webhook ID (see CallLogDirection)"),
        new("CallLogWebhookGUID", FieldDataType.Guid, 0, true, null, "Incoming or outgoing webhook GUID"),
        new("CallLogDeliveryID", FieldDataType.Integer, 0, false, null, "Outgoing delivery ID"),
        new("CallLogMessageID", FieldDataType.Text, 100, false, null, "Standard Webhooks message ID"),
        new("CallLogAttemptNumber", FieldDataType.Integer, 0, false, null, "Attempt number (outgoing) or processing attempt (incoming)"),
        new("CallLogStatus", FieldDataType.Text, 20, true, null, "WebhookCallStatus name"),
        new("CallLogHttpStatusCode", FieldDataType.Integer, 0, false, null, "HTTP status code"),
        new("CallLogDurationMs", FieldDataType.Integer, 0, false, null, "Duration in milliseconds"),
        new("CallLogRequestMethod", FieldDataType.Text, 10, false, null, "HTTP method"),
        new("CallLogRequestUrl", FieldDataType.Text, 2000, false, null, "Request URL"),
        new("CallLogRequestHeaders", FieldDataType.LongText, 0, false, null, "Request headers, redacted. Empty for successful summary rows"),
        new("CallLogRequestBody", FieldDataType.LongText, 0, false, null, "Request body, redacted and truncated. Empty for successful summary rows"),
        new("CallLogResponseHeaders", FieldDataType.LongText, 0, false, null, "Response headers, redacted"),
        new("CallLogResponseBody", FieldDataType.LongText, 0, false, null, "Response body, redacted and truncated"),
        new("CallLogError", FieldDataType.LongText, 0, false, null, "Error message"),
        new("CallLogCreatedWhen", FieldDataType.DateTime, 0, true, null, "When the call happened"),
    ];

    public static readonly WebhookColumn[] ChangeHistory =
    [
        new("ChangeHistoryGUID", FieldDataType.Guid, 0, true, null, "Change history GUID"),
        new("ChangeHistoryWebhookType", FieldDataType.Text, 20, true, null, "WebhookKind name"),
        new("ChangeHistoryWebhookID", FieldDataType.Integer, 0, true, null, "Webhook ID"),
        new("ChangeHistoryWebhookGUID", FieldDataType.Guid, 0, true, null, "Webhook GUID"),
        new("ChangeHistoryWebhookName", FieldDataType.Text, 200, true, null, "Webhook display name at the time of the change"),
        new("ChangeHistoryUserID", FieldDataType.Integer, 0, false, null, "User who made the change. 0 for system or API changes"),
        new("ChangeHistoryUserName", FieldDataType.Text, 200, true, null, "User name, or system"),
        new("ChangeHistoryAction", FieldDataType.Text, 30, true, null, "WebhookChangeAction name"),
        new("ChangeHistoryChangesJson", FieldDataType.LongText, 0, false, null, "Field changes, JSON (secret values removed)"),
        new("ChangeHistoryCreatedWhen", FieldDataType.DateTime, 0, true, null, "When the change happened"),
    ];

    public static readonly WebhookColumn[] QueueMessage =
    [
        new("QueueMessageQueueName", FieldDataType.Text, 200, true, null, "Queue name"),
        new("QueueMessageBody", FieldDataType.LongText, 0, true, null, "Message body"),
        new("QueueMessageVisibleAfter", FieldDataType.DateTime, 0, true, null, "When the message can be received"),
        new("QueueMessageDequeueCount", FieldDataType.Integer, 0, true, "0", "How many times the message was received"),
        new("QueueMessagePopReceipt", FieldDataType.Guid, 0, false, null, "Lease of the current receive"),
        new("QueueMessageCreatedWhen", FieldDataType.DateTime, 0, true, null, "When the message was enqueued"),
    ];
}
