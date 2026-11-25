# Usage Guide

Diagrams of the admin workflows, data flow, queues, and data model: [How It Works](./How-It-Works.md).

- [Installation](#installation)
- [Registration](#registration)
- [Options](#options)
- [Transports](#transports)
- [Administration](#administration)
- [Outgoing webhooks](#outgoing-webhooks)
- [Incoming webhooks](#incoming-webhooks)
- [Maintenance](#maintenance)
- [Security](#security)
- [CI/CD and environments](#cicd-and-environments)
- [Limits](#limits)
- [Known issues](#known-issues)

## Installation

Add the package to your Xperience by Kentico application:

```powershell
dotnet add package Kentico.Xperience.Labs.Webhooks.Admin
```

`Kentico.Xperience.Labs.Webhooks.Admin` is the only package: it holds the administration UI, the runtime services (event handlers, queues, background workers, the incoming endpoint), and the data model. The first start creates the module, its tables, the "Webhook blocked" notification, and the maintenance scheduled task.

## Registration

Register the services and map the incoming endpoint in `Program.cs`:

```csharp
using Kentico.Xperience.Labs.Webhooks.Admin;

builder.Services.AddKenticoLabsWebhooks()
    .AddIncomingProcessor<CrmLeadProcessor>("acme.crm-lead", "CRM lead")
    .AddOutgoingTransformer<ChatMessageTransformer>("acme.chat-message", "Chat message");

var app = builder.Build();

app.InitKentico();
// app.UseForwardedHeaders();   // behind a proxy or CDN, before UseKentico (see Security)
app.UseKentico();
app.MapKenticoLabsWebhooks();   // POST /webhooks/in/{webhookGuid}
app.Kentico().MapRoutes();
```

`AddKenticoLabsWebhooks` binds the `KenticoLabsWebhooks` configuration section, then applies the optional callback (`AddKenticoLabsWebhooks(o => o.Transport = WebhookTransport.Database)`); options are validated at startup, and the application does not start without a valid `SecretEncryptionKey` (see [Options](#options)). Without `MapKenticoLabsWebhooks()` only outgoing webhooks work. The administration adds **Development** → **Webhooks (Labs)**.

## Options

Section `KenticoLabsWebhooks` in `appsettings.json` (or the options callback):

| Option | Default | Description |
| --- | --- | --- |
| `Transport` | `Auto` | Durable queue: `Auto`, `AzureStorageQueue`, `Database`, `Custom` (see [Transports](#transports)) |
| `QueueNamePrefix` | `kentico-labs-webhooks` | Prefix of queue and blob container names |
| `SecretEncryptionKey` | — | **Required** (32+ characters). Key material that encrypts signing secrets and target credentials; startup fails without it. See [Encryption key](#encryption-key) |
| `EnvironmentName` | ASP.NET Core environment | Stored on a webhook when it is enabled; see [Enabled per environment](#enabled-per-environment) |
| `AllowInsecureTargets` | `false` | Allows http and private, loopback, link-local targets. Local development only |
| `AllowedTargetHosts` | all public hosts | Outgoing target host allowlist (`api.example.com`, `*.example.com`) |
| `AllowedObjectTypes` | `om.contact`, `om.contactgroupmember` | Object types outgoing webhooks can subscribe to |
| `MaxPendingDeliveriesPerWebhook` | `10000` | Unfinished deliveries (Pending, Sending, Failed) one outgoing webhook may have. Over it, new events of the webhook are dropped with a warning. Each instance also buffers at most 20,000 events in memory |
| `CallLogRetentionDays` | `30` | Days the call log, finished deliveries, dead letters, and incoming body blobs are kept. Pending deliveries of a Blocked webhook older than this are deleted too (those events are never sent). It also limits how long event payloads are stored |
| `ChangeHistoryRetentionDays` | `365` | Days change history is kept |
| `SecretRotationWindow` | `24:00:00` | How long the previous signing secret or API key works after a rotation |
| `MaxLoggedBodyBytes` | `16384` | Logged bodies are truncated to this size |
| `Buffer:FlushInterval` | `00:00:01` | How often buffered events are written to the database |
| `Buffer:MaxBatchSize` | `500` | Deliveries per database write |
| `Sender:Enabled` | `true` | Runs the outgoing sender on this instance |
| `Sender:MaxConcurrentSends` | `8` | Parallel requests per instance. A slow target holds a slot for up to its timeout, so raise it when targets are slow |
| `Sender:DefaultTimeout` | `00:00:10` | Request timeout when the webhook sets none. Each request uses its webhook's timeout; there is no other client timeout |
| `Sender:DefaultMaxAttempts` | `8` | Attempts per delivery when the webhook sets none |
| `Sender:BackoffBase`, `Sender:BackoffMax` | `5 s`, `1 h` | Retry delay: doubles per attempt (±20 %), up to the maximum |
| `Sender:PollInterval`, `Sender:VisibilityTimeout` | `1 s`, `2 min` | Queue polling and message lease |
| `Sender:ClaimRetryDelay`, `Sender:BlockedRecheckDelay` | `2 s`, `1 min` | Waits for a delivery behind an older one, and for a Blocked webhook |
| `Sender:MaxBatchDeliveries` | `50` | Deliveries per batched request |
| `Sender:MaxDequeueCount` | `10` | Unexpected errors before a message moves to the dead-letter queue |
| `Incoming:*` | | See [Incoming webhooks](#incoming-webhooks) |

### Encryption key

`SecretEncryptionKey` encrypts signing secrets and target credentials (AES-GCM). Use the same key on every instance of an environment and a different key per environment, and keep it out of source control (environment variables, user secrets, or your secret store). Generate one in PowerShell:

```powershell
[Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
```

Each encrypted value is bound to its object type, object GUID, and column, so a value copied to another webhook or column does not decrypt. A database restored from another environment can't decrypt that environment's secrets: regenerate them (see [Enabled per environment](#enabled-per-environment)). Changing the key has the same effect.

## Transports

Outgoing deliveries and queued incoming calls go through a durable queue. One setting, `KenticoLabsWebhooks:Transport`, chooses it, so it can differ per environment:

| Value | Queue |
| --- | --- |
| `Auto` (default) | Azure Storage Queues when an Azure storage account is configured (`CMSAzureAccountName`, `CMSAzureSharedKey`, and `CMSAzureQueueEndPoint` / `CMSAzureBlobEndPoint` for other endpoints; SaaS sets them for every environment), otherwise the database table |
| `AzureStorageQueue` | Azure Storage Queues; startup fails without a storage account (recommended in SaaS) |
| `Database` | The `KenticoLabsWebhooks_QueueMessage` table, for hosting without Azure storage |
| `Custom` | Your own `IWebhookOutbox` and `IWebhookInbox` registrations (for example Azure Service Bus) |

The library creates its queues (`{prefix}-outgoing`, `{prefix}-incoming`, each with `-dead-letter`) and the blob container `{prefix}-incoming` (large incoming bodies). The event log entry `KenticoLabsWebhooks` / `TRANSPORT` and the dashboard show the transport in use and why; the dashboard warns when `Auto` fell back to the database.

- Give every environment its own storage account. Sharing one between environments is not supported: they would take each other's messages.
- The queues are a trust boundary: anyone with the storage account key (or write access to the database, with the `Database` transport) can add queued incoming calls, which skip the endpoint's checks. Protect them like the encryption key.
- Add an [Azure Storage lifecycle management](https://learn.microsoft.com/en-us/azure/storage/blobs/lifecycle-management-overview) rule that deletes old blobs in the `{prefix}-incoming` container. The maintenance task deletes old body blobs too, but it looks at only the first 2,000 blobs per run.

**Switching transports**: messages are not moved between queues. Pending deliveries in the old queue are not lost (they stay in the database), and the maintenance task queues stalled deliveries again on the new transport after 5 minutes. Queued incoming calls and dead letters in the old queue stay there: drain them (dashboard: pending and inbox counts at 0) before switching.

## Administration

The **Webhooks (Labs)** application (Development category) is global, not tied to a workspace or channel. Its side navigation: **Dashboard**, **Outgoing webhooks**, **Incoming webhooks**, **Call log**, **Test console**.

### Permissions

Assign them in **Role management** → role → **Permissions** → *Webhooks (Labs)*:

| Permission | Allows |
| --- | --- |
| View | Open the application: dashboard, listings, call log, change history, test console previews |
| Create | Create webhooks |
| Update | Edit webhooks, enable them in this environment; generate, rotate, and revoke signing secrets and API keys; set the outgoing target credential; send test console requests, sign test console previews with the stored secret, flush the buffer |
| Delete | Delete webhooks |
| Replay deliveries | Replay and skip deliveries, replay dead-lettered incoming calls |

Update is a trusted permission: it can change a webhook's target and credential, so give it only to administrators you trust with the connected systems. View shows target URLs, so keep secrets out of URLs (use the target credential).

### Dashboard

The landing page shows, for the last 24 hours (hourly) or 7 days (daily), for all webhooks or one:

- calls and failures (failed or rejected) over time, and calls per webhook;
- **Blocked webhooks**, with a link to the call log entry of the delivery that blocked each one;
- pending deliveries (and how many are held by Blocked webhooks), outbox and inbox messages, dead letters;
- the transport (configured and in use, and why), the environment name, and whether the sender and incoming worker run on this instance;
- warnings when `Auto` fell back to the database, the incoming endpoint is not mapped, or webhooks are disabled in this environment;
- **Replay incoming dead letters** (Replay deliveries permission): queues every dead-lettered incoming call again.

### Listings

**Outgoing webhooks**: name, target host, events (the first, then "+N more"), status, last delivery. **Incoming webhooks**: name, processor, authentication, status, last call and its status. Status is one of:

| Status | Meaning |
| --- | --- |
| Active / Enabled | Sending or accepting. An outgoing webhook with failed attempts shows their number in the tooltip |
| Blocked | A delivery failed its last attempt; later events are held until it is replayed or skipped |
| Disabled | Not enabled |
| Disabled here | Enabled in another environment; nothing is sent or accepted here. The row action **Enable in this environment** enables it |

### Webhook tabs

Outgoing webhooks: **General** (name, code name, target URL, transformer, Enabled, ordering, attempts, timeout, batching), **Filters**, **Authentication**, **Notifications** (users who get the "Webhook blocked" email), **Settings** (transformer settings), **Call log**, **Change history**. Incoming webhooks: **General** (endpoint URL with a copy button, processor, queued or inline, Enabled, rate and size limits), **Authentication** (signature or API key, IP allowlist), **Settings**, **Call log**, **Change history**.

Target URLs must use HTTPS and must not resolve to private, loopback, or link-local addresses unless `AllowInsecureTargets` is set (checked on save and before every request, connecting only to the checked addresses).

### Call log

**Call log** lists every call of every webhook, newest first; filter by direction, status, webhook, and period (last hour, 24 hours, 7 days); search by message ID. Each webhook's **Call log** tab lists its own calls. Selecting a call opens its detail: time, webhook, status, HTTP status, duration, attempt, message ID, delivery, URL, error, and the request and response headers and bodies. Successful calls keep a summary only; failed calls keep the redacted request and response:

- These headers always show `[redacted]` (a fixed list, no option): `Authorization`, `Proxy-Authorization`, `Cookie`, `Set-Cookie`, `webhook-signature`, `X-Api-Key`, and each webhook's own credential header (outgoing custom header, incoming API key header).
- Query string values (and the fragment) of the URL are masked; the path is kept. A target URL with a secret in its path is stored and shown as is, also to View users: put secrets in the target credential, not in the URL.
- Bodies are truncated to `MaxLoggedBodyBytes`.
- Incoming calls rejected before authentication keep a summary row only (see [What the endpoint checks](#what-the-endpoint-checks)).
- An incoming call with a message ID has status **Processing** while it is handled (its duplicate claim, see below).

To remove more (for example personal data in bodies), change rows before they are saved: the library writes them through `IInfoProvider<CallLogInfo>`, inserting new rows and updating incoming claim rows, so handle both events, for example in a module:

```csharp
using CMS;
using CMS.Core;
using CMS.DataEngine;
using Kentico.Xperience.Labs.Webhooks.Admin.Data;

[assembly: RegisterModule(typeof(CallLogRedactionModule))]

public sealed class CallLogRedactionModule() : Module(nameof(CallLogRedactionModule))
{
    // Incoming webhook whose bodies carry personal data.
    private static readonly Guid crmWebhook = new("6f1c0c55-2b7a-4f53-9d55-0f5e2d1c8a10");

    protected override void OnInit(ModuleInitParameters parameters)
    {
        base.OnInit(parameters);
        CallLogInfo.TYPEINFO.Events.Insert.Before += (_, e) => Redact((CallLogInfo)e.Object);
        CallLogInfo.TYPEINFO.Events.Update.Before += (_, e) => Redact((CallLogInfo)e.Object);
    }

    private static void Redact(CallLogInfo row)
    {
        if (row.CallLogWebhookGUID == crmWebhook && !string.IsNullOrEmpty(row.CallLogRequestBody))
        {
            row.CallLogRequestBody = "[removed]";
        }
    }
}
```

The test console shows the saved row, so it shows what your handler stored.

Actions (Replay deliveries permission):

- **Replay delivery** (outgoing): sends the delivery again with a new round of attempts. It keeps its message ID and sequence number, so it goes before newer deliveries of the webhook.
- **Skip delivery** (outgoing, Failed or Pending): marks it Skipped, so newer deliveries can go.
- Replaying or skipping the delivery that blocked a webhook makes it Active again; the held events follow in order.
- **Replay call** (incoming calls that went to the dead-letter queue after their last attempt): queues the call again with a fresh attempt count, while its dead letter (and body blob) still exists.

### Test console

- **Send to an outgoing webhook**: sends a ping (`webhook.ping`, the default) or a sample event of a built-in type to the webhook's target and shows the status, duration, message ID, and the request and response as saved in the call log. Every test payload has `"test": true` next to `type`, `timestamp`, and `data` (real events never have it; transformers can read `WebhookEnvelope.IsTest`), so receivers can ignore test calls. It uses the same transformer, signature, URL rules, and target credential as deliveries, but it is sent directly, not through the queue: no delivery is created, so the webhook's order, sequence numbers, failure count, and Blocked state are not affected, and it works for blocked or disabled webhooks. The call is written to the call log (error text "Sent from the test console"). Needs Update.
- **Flush delivery buffer now**: writes buffered events to the database on every instance (web farm task) instead of waiting for the next flush. Needs Update.
- **Call an incoming webhook**: shows the endpoint URL, the signed content (`{id}.{timestamp}.{body}`), the `webhook-signature` for a body and timestamp you choose, and a ready `curl` command. Enter the signing secret to compute the signature (it is used once and never stored or logged), or sign with the stored secret (only the signature is shown). The curl command never contains a secret: API key webhooks get an `<api-key>` placeholder, signatures without a secret a `<signature>` placeholder. The timestamp must be within `Incoming:TimestampTolerance` when the request arrives.

### Secrets and rotation

Signing secrets (`whsec_…`) and API keys (`whk_…`) are generated on the **Authentication** tab and shown **once**, with a copy button; afterwards the tab shows when the secret was set and its last characters. **Rotate** creates a new value and keeps the previous one working for `SecretRotationWindow` (default 24 hours):

- outgoing requests carry two signatures (`v1,<new> v1,<old>`), so the receiver can switch to the new secret at any time during the window;
- incoming calls are accepted with either signature or API key.

While a rotation runs, the tab shows "The previous secret expires at …" and **Revoke previous now**, which ends the window at once. Generating, rotating, and revoking need Update. Signing secrets and the target credential are encrypted (AES-GCM, key from `SecretEncryptionKey`, see [Encryption key](#encryption-key)); API keys are stored as SHA-256 hashes. Secrets never appear in CI/CD files, the change history (only "changed"), logs, or the call log. Processor and transformer settings (Settings tab) are stored as plain JSON and shown to View users: never put secrets there.

### Enabled per environment

Enabling a webhook stores the environment it was enabled in (`EnvironmentName`, default the ASP.NET Core environment name). A webhook whose stored environment differs from the current one (a database copied from production to QA, or definitions restored through CI/CD, which never carry the environment) counts as disabled here: it gets no events, sends nothing, and its endpoint answers 404. The listings show **Disabled here** with the **Enable in this environment** action, and the General tab explains it.

Secrets encrypted with another environment's `SecretEncryptionKey` can't be decrypted: the Authentication tab shows **Regenerate signing secret**, and requests fail ("generate a new secret") until it is regenerated and given to the other system. Give every environment its own key and endpoint secrets.

### Blocked notification

When a delivery fails its last attempt, the webhook becomes Blocked: the event log gets `WEBHOOK_BLOCKED`, the listing and dashboard show it, and each user selected on the webhook's **Notifications** tab gets the **Webhook blocked** notification email (`KenticoLabsWebhooks_WebhookBlocked`, one message per user, sent with `IEmailService`). The library creates the notification in the **Notifications** application when it is missing and never changes it afterwards, so you can edit its subject and content there. Placeholders:

| Placeholder | Value |
| --- | --- |
| `{{WebhookName}}`, `{{WebhookCodeName}}` | The blocked webhook |
| `{{FailedDeliveryId}}`, `{{MessageId}}` | The delivery that failed its last attempt |
| `{{LastError}}`, `{{AttemptCount}}` | Error of the last attempt and attempts made |
| `{{CallLogUrl}}` | Call log entry of the last attempt (replay or skip there) |
| `{{WebhookUrl}}` | The webhook in the administration |

Links are `https://{ServiceDomain}/admin/...`: the host (and optional port) comes from `SystemEmailOptions.ServiceDomain`, the domain of links in system emails, and the scheme is `http` only when `UrlResolveOptions.UseSSL` is `false`. Without a service domain the email is still sent with empty links, and an error is logged once an hour. Notifications need email sending: a [sending domain for system emails](https://docs.kentico.com/documentation/developers-and-admins/configuration/notifications) (set automatically in SaaS) and an email client (SMTP, SendGrid).

### Change history

Every create, update, enable, disable, secret change, and delete is recorded with the user and the changed fields, including changes made through the API. Secret values are shown only as *changed*. Secret rotation and deletes also go to the event log.

### Event log

The library logs through `ILogger` with the category `KenticoLabsWebhooks`; Xperience's event log provider writes the entries to the event log with that Source and the event code (for example `WEBHOOK_BLOCKED`, `TRANSPORT`) as the Event code. Information entries (for example `TRANSPORT`) reach it only when `Logging:XperienceEventLog:LogLevel` allows the category (the project template's `Kentico` prefix rule does).

## Outgoing webhooks

### Events

| Event type | Raised when | `data` |
| --- | --- | --- |
| `object.created`, `object.updated`, `object.deleted` | An object of an allowed type (`AllowedObjectTypes`) changes | `objectType`, `id`, `guid`, `codeName`, `displayName`, `changedColumns` (updates), `fields` (without sensitive, binary, and password/secret/token-like columns) |
| `content.published`, `content.unpublished`, `content.deleted` | A reusable content item is published, unpublished, deleted | `id`, `guid`, `name`, `displayName`, `contentType`, `language`, `workspace` |
| `page.published`, `page.unpublished`, `page.deleted` | A page is published, unpublished, deleted | as content, plus `channel` and `treePath` |
| `form.submitted` | A form record is created | `form`, `formDisplayName`, `itemId`, `channel`, `fields` |
| `workflow.step_changed` | A content item or page moves to another workflow step | content data plus `itemKind`, `originalStep`, `step`, `userId` |
| `custom.<name>` | Your code calls `IWebhookEventPublisher.PublishAsync` | your object |

Filters (Filters tab) narrow events by content type, channel, workspace, object type, and form; an empty filter matches everything. Events are filtered at the source against a cached list of enabled webhooks, so events nobody subscribes to cost no database write.

### Delivery

Event handlers add deliveries to an in-memory buffer and return. Every `Buffer:FlushInterval` the buffer writes them to the database with a per-webhook sequence number and queues their IDs; a background sender on each instance sends them. Each request has the Standard Webhooks headers `webhook-id` (the message ID, the same for every retry), `webhook-timestamp`, and `webhook-signature`, plus the target credential when set. Receivers should verify the signature and deduplicate on `webhook-id` (delivery is at least once).

- The sender connects to targets directly: it ignores system and `HTTP_PROXY` / `HTTPS_PROXY` proxies, so targets must be reachable without one.
- Each request uses its webhook's timeout (or `Sender:DefaultTimeout`) and holds one of the `Sender:MaxConcurrentSends` slots until it ends.

- **Order**: by default strictly per webhook: no delivery is sent until every older one was delivered (one request in flight per webhook). **In order per source object** only orders deliveries of the same object (more throughput).
- **Retries**: exponential backoff up to the webhook's attempts (or `Sender:DefaultMaxAttempts`). After the last attempt the delivery is Failed, the webhook is **Blocked**, and the message goes to the dead-letter queue. Later events are stored and held until an administrator replays or skips the failed delivery.
- **Batching** ("Send in batches", strict order only, transformer with `SupportsBatching`): ready deliveries go in one request (the pass-through transformer sends a JSON array of `{id, type, timestamp, data}`). Its `webhook-id` is `msg_` + 32 hex characters, a hash of the member message IDs, so a retry of the same batch keeps it.
- **Limit**: a webhook gets at most `MaxPendingDeliveriesPerWebhook` (10,000) unfinished deliveries; over it, new events are dropped with a warning in the event log.
- Disabling or deleting a webhook drops its buffered and unsent deliveries.

### Write a transformer

A transformer turns an event envelope into the request (URL, method, headers, body). The built-in `kentico.passthrough` sends `{type, timestamp, data}` as JSON. `WebhookPayloadFilter` helps allowlist, remove, or hash fields.

```csharp
public sealed class ChatMessageTransformer : IOutgoingWebhookTransformer<ChatMessageSettings>
{
    public Task<OutgoingWebhookRequest> TransformAsync(OutgoingWebhookContext<ChatMessageSettings> context, CancellationToken cancellationToken) =>
        Task.FromResult(OutgoingWebhookRequest.Json(context, new
        {
            channel = context.Settings.Channel,
            // Selected fields only: event data can hold personal data (form fields, contacts).
            text = $"{context.Envelope.Type}: {Read(context.Envelope.Data, "displayName") ?? Read(context.Envelope.Data, "formDisplayName")}",
        }));

    private static string? Read(JsonElement data, string property) =>
        data.ValueKind == JsonValueKind.Object && data.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}

public sealed class ChatMessageSettings
{
    [TextInputComponent(Label = "Channel", Order = 1)]
    [RequiredValidationRule]
    public string Channel { get; set; } = "#general";
}

builder.Services.AddKenticoLabsWebhooks()
    .AddOutgoingTransformer<ChatMessageTransformer>("acme.chat-message", "Chat message");
```

The **Settings** tab builds its form from the settings class (editing component and validation rule attributes, as on model-based admin pages); values are stored as JSON on the webhook. The library adds the signature headers after the transform; headers with those names, `Content-Type`, and the credential header from the transformer are ignored. The full sample is `examples/DancingGoat/Webhooks/ChatMessageTransformer.cs`.

### Custom events

```csharp
public sealed class OrderShippedHandler(IWebhookEventPublisher publisher)
{
    public Task Handle(Order order, CancellationToken cancellationToken) =>
        publisher.PublishAsync("order-shipped", new { order.Id, order.Number }, orderingKey: $"order:{order.Id}", cancellationToken);
}
```

Webhooks subscribe with **Custom events** on the Filters tab (`order-shipped`, sent as `custom.order-shipped`).

## Incoming webhooks

### Map the endpoint

The library does not add the endpoint by itself: call `app.MapKenticoLabsWebhooks()` after `app.UseKentico()` (see [Registration](#registration)). The endpoint is anonymous (the webhook's signing secret or API key is the credential), has no antiforgery check, answers with `Cache-Control: no-store`, and never shows status code error pages. Serve it over HTTPS only. `MapKenticoLabsWebhooks()` returns the endpoint builder, so you can add conventions such as `.RequireHost("hooks.example.com")`. Without the call every incoming webhook answers 404, the event log gets `INCOMING_ENDPOINT_NOT_MAPPED`, and the dashboard warns.

### What the endpoint checks

Checks run in this order; the first failure answers. Cheap checks run before the body is read, so a caller without the credential costs little:

| Check | Response |
| --- | --- |
| The webhook exists and is enabled in this environment | 404, no body (the same for unknown and disabled webhooks) |
| IP allowlist, when set | 403 |
| Headers: Standard Webhooks needs `webhook-id`, `webhook-signature`, and a `webhook-timestamp` within `Incoming:TimestampTolerance`; API key webhooks need the right key (they are authenticated here) | 401 `{"error": "Authentication failed."}` |
| API key webhooks: rate limit (see below) | 429 with `Retry-After` |
| `Content-Length` within the webhook's largest payload, or `Incoming:MaxPayloadBytes` (1 MB) | 413 |
| Standard Webhooks: calls per minute from the client address that are not authenticated yet, `Incoming:UnauthenticatedRateLimitPerMinute` (120; `0` turns it off). Per instance; IPv6 addresses count per /64. A call gives its count back when its signature is valid, so only failed attempts use it up | 429 with `Retry-After` |
| Body read: within the size limit, and within `Incoming:BodyReadTimeout` (30 s) | 413 too large, 408 too slow, 400 broken body |
| Standard Webhooks: signature, checked against the current signing secret and, during a rotation, the previous one | 401 |
| Standard Webhooks: rate limit (see below) | 429 with `Retry-After` |
| Duplicate message ID (see below) | 200 `{"messageId": "...", "duplicate": true}`; 409 while the same message is being handled |
| The webhook's processor is registered | 503 |

The rate limit is the webhook's requests per minute, or `Incoming:DefaultRateLimitPerMinute` (600): a fixed one-minute window per webhook and instance that counts authenticated calls only, so calls without the credential can't use up the real sender's budget.

Call log and last call:

- Calls rejected before authentication (disabled webhook, IP allowlist, headers or signature, size, body read, client address limit) get a summary row without headers or body, at most one per webhook and reason per minute on each instance; the next row says how many calls were not logged. They don't change the webhook's last call. Anyone who knows the URL can send such calls, so they must not fill the call log.
- Authenticated calls write a full row (summary for duplicates and rate-limited calls) and update the webhook's last call and status.
- The reason for a 401 is written only to the call log.

#### Authentication

- Standard Webhooks (default): `webhook-id`, `webhook-timestamp`, `webhook-signature` (`v1,<base64>`, several space-separated signatures allowed), checked against the current signing secret and, during a rotation, the previous one. The timestamp must be within `Incoming:TimestampTolerance` (5 minutes) of the server time.
- API key: the key in the webhook's header (default `X-Api-Key`), compared by hash with the current key and, during a rotation, the previous one. API keys have no replay protection (a captured request can be sent again), so set the webhook's IP allowlist when you use one.

**Duplicates**: the message ID is the `webhook-id` header. API key webhooks without `webhook-id` use the first header present from `Incoming:DeliveryIdHeaders` (default `X-Request-Id`, `Idempotency-Key`); without one every call is processed. IDs longer than 100 characters are replaced by their SHA-256 hash.

- An authenticated call claims its message ID before it is processed: it inserts its call log row with status **Processing**, and a unique index on webhook and message ID lets only one call hold it, across all instances.
- A call whose message ID was already accepted (queued, or processed successfully) is answered 200 and not processed again. A call whose message ID is being handled is answered 409.
- When the call ends, the row gets its final status: Succeeded keeps the message ID taken; any other status (rejected, failed, timed out) frees it, so the sender's retry is processed.
- A Processing claim older than `Incoming:ProcessorTimeout` + 5 minutes is from an instance that stopped mid-call; it is marked Failed and the next call with the message ID takes it over.

### Queued and inline processing

- **Queued** (default): the call goes to the inbox queue and the endpoint answers `202 {"messageId": "..."}`. A background worker on each instance runs the processor. `RetryLater`, an exception, or a timeout puts the call back with exponential backoff (`Incoming:BackoffBase` 10 s, `Incoming:BackoffMax` 10 minutes, or the processor's delay); after `Incoming:MaxAttempts` (5) the call moves to the dead-letter queue, from where the call log or the dashboard can replay it. Each run writes a call log row (method `QUEUE`). Bodies larger than `Incoming:LargeBodyThresholdBytes` (48 KB) go to the blob container with the Azure transport; the database transport keeps the body in the queue row.
- **Inline**: the processor runs during the request and its result is the response: `Success` → its status and body, `Rejected` → its 4xx status and `{"error": reason}`, `RetryLater` → 503 (with `Retry-After`), exception → 500 `{"error": "Processing failed."}` (details only in the call log and event log), timeout → 503. Use it for quick work the sender needs an answer from.

Processors run in their own DI scope with the timeout `Incoming:ProcessorTimeout` (30 s). `Incoming:WorkerEnabled = false` turns the queue worker off on an instance; `Incoming:MaxConcurrentProcessing` (4) limits parallel runs. A webhook deleted or disabled before its queued call runs drops the call (call log row *Failed*).

- Processors never get the `Authorization`, `Proxy-Authorization`, and `Cookie` headers or the API key header, in queued and inline mode alike.
- The reason of `IncomingWebhookResult.Rejected` goes to the sender as written: don't put internal details in it.
- Processors must honour the cancellation token. At the timeout the call is answered (inline: 503) or retried (queued), but a processor that ignores the token keeps running: its DI scope and its slot (the message ID on this instance for inline calls, a worker slot for queued ones) are held until it ends. An inline timeout frees the message ID, so the sender's retry can run on another instance meanwhile.

### Write a processor

```csharp
public sealed class CrmLeadProcessor(IInfoProvider<ContactInfo> contacts) : IIncomingWebhookProcessor<CrmLeadSettings>
{
    public async Task<IncomingWebhookResult> ProcessAsync(IncomingWebhookContext<CrmLeadSettings> context, CancellationToken cancellationToken)
    {
        var lead = context.DeserializeBody<Lead>();
        if (lead?.Email is null)
        {
            return IncomingWebhookResult.Rejected(422, "The body needs an email.");
        }
        // ... create or update the contact
        return IncomingWebhookResult.Success();
    }
}

builder.Services.AddKenticoLabsWebhooks()
    .AddIncomingProcessor<CrmLeadProcessor>("acme.crm-lead", "CRM lead");
```

`context` has the message ID, timestamp, headers (without credential headers), raw body, the typed settings, `IsQueued`, and `AttemptNumber`. Processors must be idempotent: a queued call can run more than once. The built-in `kentico.log` processor writes a summary to the event log (useful for testing). The DancingGoat sample `examples/DancingGoat/Webhooks/ContactUpsertProcessor.cs` creates or updates a contact from `{email, firstName, lastName}`.

### High-volume senders

Bulk sources (for example a flow that posts thousands of leads) should use queued processing, a rate limit that fits the source, and a processor that does little per call. To route them into your own queue, set `Transport` to `Custom` and register your `IWebhookOutbox` and `IWebhookInbox` (for example over Azure Service Bus):

```csharp
builder.Services.AddSingleton<IWebhookInbox, ServiceBusWebhookInbox>();
builder.Services.AddSingleton<IWebhookOutbox, ServiceBusWebhookOutbox>();
builder.Services.AddKenticoLabsWebhooks(o => o.Transport = WebhookTransport.Custom);
```

The endpoint still checks, logs, and deduplicates each call; your inbox receives the queued message (JSON with the body inline, base64) and the library's worker reads it back. To process the messages yourself, set `Incoming:WorkerEnabled = false` and read your queue in your own service. A custom inbox gets the body inline, so it must accept messages as large as `MaxPayloadBytes` (×4/3 for base64). The dashboard shows no queue counts and dead-letter replay is not available for a custom transport.

## Maintenance

The scheduled task **Webhooks (Labs) maintenance** (`KenticoLabsWebhooks_Maintenance`, every 5 minutes; created at the first start, change its schedule in **Scheduled tasks**) does:

- requeues stalled deliveries: the oldest unsent delivery of each active webhook (per ordering key for per-object ordering) when it is due for more than 5 minutes (its queue message was lost, or the enqueue failed) or its sender's claim expired;
- deletes call log rows older than `CallLogRetentionDays` and change history older than `ChangeHistoryRetentionDays`;
- deletes finished deliveries (succeeded, skipped, dropped, and failed ones that no longer block a webhook) older than `CallLogRetentionDays`, and database queue rows of finished deliveries (duplicate messages);
- deletes Pending deliveries of Blocked webhooks older than `CallLogRetentionDays` (not the delivery that blocked the webhook); those events are never sent, and the event log gets `BLOCKED_BACKLOG_PURGED`;
- deletes outgoing dead letters whose delivery was replayed or skipped, dead letters older than `CallLogRetentionDays` (with their incoming body blobs), and leftover blobs older than that (only the first 2,000 blobs per run; add a lifecycle rule, see [Transports](#transports)).

Its last result (counts and errors) shows in **Scheduled tasks**. The task needs `AddKenticoLabsWebhooks`; without it, it only reports that.

## Security

- **Signatures**: every outgoing request is signed (Standard Webhooks, HMAC-SHA256). Receivers must verify the signature and the timestamp. SaaS outbound IP addresses are not published, so receivers **cannot allowlist Xperience SaaS by IP**: signature verification is the only check.
- **Incoming**: Standard Webhooks signatures are the default and recommended option, also in SaaS; use API keys only for senders that can't sign, and then set the IP allowlist (API keys have no replay protection). The IP allowlist is an extra check, not a replacement. Serve the endpoint over HTTPS only.
- **Secrets**: per webhook, shown once, never logged; encrypted with the required `SecretEncryptionKey` (see [Encryption key](#encryption-key)). Settings JSON (Settings tab) is plain text: not for secrets.
- **Outbound URLs**: HTTPS only, no private, loopback, or link-local addresses (DNS checked before every request; redirects are not followed; no proxy), optional `AllowedTargetHosts`. View users see target URLs: keep secrets in the target credential, not the URL.
- **CDN or proxy in front of the site**: exclude `/webhooks/in/*` from caching (the endpoint sends `Cache-Control: no-store`) and pass the request body and headers through unchanged (the signature covers the exact body). The endpoint uses `HttpContext.Connection.RemoteIpAddress` as the client address for the IP allowlist and the limit on unauthenticated calls (the per-webhook rate limit does not use it). Behind a proxy, call `app.UseForwardedHeaders()` with your proxies in `KnownProxies` / `KnownNetworks` before `app.UseKentico()`; see [Configure ASP.NET Core to work with proxy servers and load balancers](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/proxy-load-balancer). Don't set `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` unless only your proxy can reach the site: it trusts `X-Forwarded-For` from any caller, so anyone can pass the IP allowlist.
- **Queues**: storage account key and database write access can add queued incoming calls; see [Transports](#transports).
- **Data**: outgoing object events leave out sensitive columns; use a transformer with `WebhookPayloadFilter` to allowlist or hash personal data, and a `CallLogInfo` handler to keep it out of the call log (see [Call log](#call-log)). There is no personal data collector or eraser for webhook data: payloads in deliveries, the call log, queues, and blobs are kept until `CallLogRetentionDays` ends, so keep it as short as you need.

## CI/CD and environments

Webhook definitions (`kenticolabswebhooks.outgoingwebhook`, `kenticolabswebhooks.incomingwebhook`) take part in CI/CD; secrets, runtime state, and the enabled environment are excluded. Deliveries, call log, change history, and queue rows never do.

- Definitions start in the codebase and deploy with the first release. Afterwards administrators own them in each environment: set the CD repository's `RestoreMode` to `Create` in `repository.config` (it only adds new objects and never changes existing ones), so later deployments don't overwrite environment changes. See [Continuous Deployment](https://docs.kentico.com/documentation/developers-and-admins/ci-cd/continuous-deployment).
- A webhook arrives **disabled** in the target environment (no stored environment) and without secrets: enable it there and generate its secrets. This keeps QA from calling production endpoints after a database copy.
- Xperience continuous integration is a development feature; don't enable it in production or SaaS.

## Limits

This is a Kentico Labs project (limited support):

- Events in the in-memory buffer are lost if the process crashes before the next flush (default 1 second); a normal shutdown flushes. Events raised on different instances in the same flush window are ordered by flush time.
- Delivery is at least once: receivers must deduplicate on `webhook-id`.
- Strict order allows one request per webhook at a time (about 5 calls per second at 200 ms per call); batching and per-object order raise throughput.
- Rate limits are per instance; in a web farm each instance has its own budget. Multi-instance behavior (web farm signals, queue claims, duplicate claims) is not covered by the automated tests.
- Incoming duplicates are detected through the call log, so only while it keeps the accepted row (`CallLogRetentionDays`).
- `form.submitted` knows the channel only for submissions made in a website channel request; page events carry `treePath`, not the URL.
- Dashboard queue counts of Azure Storage Queues are approximate.

## Known issues

- **Development with Xperience continuous integration on**: concurrent saves of CI-tracked objects (for example two editors, or parallel automated tests, saving a content item and a webhook, role, or user at the same moment) can deadlock in Xperience's CI repository code: a content item save holds a table lock on `CI_FileMetadata` and waits for the repository's `serialize.lock` file, while the other save holds the file lock and reads `CI_FileMetadata`. SQL Server can't detect the cycle; requests time out ("Execution Timeout Expired") until the application restarts. It is not caused by this library, and it affects only environments with continuous integration enabled (development). Avoid concurrent CI-tracked saves there; this repository's tests run with one Playwright worker locally, and its CI pipeline turns Xperience continuous integration off (`--kxp-ci-disable`) so tests can run in parallel.
