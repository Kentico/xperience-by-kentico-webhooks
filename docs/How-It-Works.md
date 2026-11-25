# How It Works

Diagrams of the Webhooks (Labs) library: what administrators do, how data moves in and out of Xperience, how the queues are used, and which tables each step reads and writes. The [Usage Guide](./Usage-Guide.md) has the options, code samples, and details; this page shows how the parts fit together.

- [The big picture](#the-big-picture)
- [Admin workflows](#admin-workflows)
- [Outgoing pipeline](#outgoing-pipeline)
- [Incoming pipeline](#incoming-pipeline)
- [Queues and Azure Storage](#queues-and-azure-storage)
- [Data model](#data-model)

## The big picture

Outgoing webhooks turn Xperience events into signed HTTP requests to other systems. Incoming webhooks give other systems one URL per webhook, check each call, and hand it to a processor written in C#. Both directions use a durable queue, write every call to the call log, and are set up in the **Webhooks (Labs)** application.

```mermaid
flowchart TB
    subgraph OUT["Outgoing: Xperience calls other systems"]
        direction LR
        EV["Xperience event<br/>(object, content item, page,<br/>form, workflow, custom)"] --> ST["Filter and store<br/>Delivery rows"]
        ST --> QO[["Outgoing queue"]]
        QO --> SN["Sender: transform,<br/>sign, send, retry"]
        SN -- "signed request" --> EX1["Netlify, Slack,<br/>CRM, ..."]
    end
    subgraph IN["Incoming: other systems call Xperience"]
        direction LR
        EX2["CRM, payment<br/>system, ..."] -- "signed or API key call" --> EP["Endpoint<br/>/webhooks/in/{guid}:<br/>checks, auth, duplicates"]
        EP --> QI[["Incoming queue"]]
        QI --> WK["Worker"]
        WK --> PR["Processor<br/>(your C# code)"]
        EP -. "Inline mode" .-> PR
    end
    OUT ~~~ IN
```

Every call in both directions goes to the call log. Administrators set up webhooks, read the call log, and replay failures in the application; the queue is Azure Storage or a database table (see [Queues and Azure Storage](#queues-and-azure-storage)).

A developer adds the library once; administrators do the rest in the administration:

```mermaid
flowchart TB
    A["dotnet add package<br/>Kentico.Xperience.Labs.Webhooks.Admin"] --> B["Set SecretEncryptionKey<br/>(required, one per environment,<br/>not in source control)"]
    B --> C["Program.cs: AddKenticoLabsWebhooks()<br/>+ processors and transformers"]
    C --> D["Program.cs: UseForwardedHeaders()<br/>(behind a proxy) before UseKentico(),<br/>then MapKenticoLabsWebhooks()"]
    D --> E["First start creates the module, tables,<br/>Webhook blocked notification,<br/>and maintenance scheduled task"]
```

The application fails at startup without `SecretEncryptionKey`. Each environment needs its own key; keep it in environment configuration or a secret store, not in `appsettings.json` in source control.

## Admin workflows

The application is **Development** → **Webhooks (Labs)**. Its side navigation: **Dashboard**, **Outgoing webhooks**, **Incoming webhooks**, **Call log**, **Test console**. Permissions: **View**, **Create**, **Update** (edit, enable, secrets and credentials, test console sends), **Delete**, and **Replay deliveries**. Update is a trusted admin permission: it covers generating, rotating, and revoking secrets.

### Set up an outgoing webhook

```mermaid
flowchart TD
    A["Outgoing webhooks → New outgoing webhook<br/>Name, Target URL, Transformer, Ordering,<br/>Attempts, Timeout, Send in batches.<br/>Leave Enabled off."] --> B["Filters tab<br/>Events, Custom events, Content types,<br/>Channels, Workspaces, Object types, Forms"]
    B --> C["Authentication tab<br/>Generate signing secret (shown once, copy it).<br/>Target authentication: Signature only, Bearer token,<br/>Basic authentication, Custom header + Credential"]
    C --> D["Give the signing secret to the receiver"]
    D --> E["Notifications tab<br/>Users who get the Webhook blocked email"]
    E --> F["Settings tab<br/>Transformer settings (when it has any)"]
    F --> G["Test console → Send to an outgoing webhook<br/>Ping (webhook.ping) or a sample event,<br/>marked test: true"]
    G --> H{"2xx response?"}
    H -- No --> I["Open the saved call log row,<br/>fix URL, secret, or transformer"]
    I --> G
    H -- Yes --> J["General tab: Enabled<br/>(stores this environment)"]
    J --> K["Dashboard and Call log tab:<br/>watch calls and failures"]
```

The test console sends directly, not through the queue, so it works while the webhook is still disabled and doesn't change its order, failure count, or Blocked state. The result panel shows the saved call log row.

Three common setups:

| Tab and field | Rebuild a static site | Post form submissions to chat | Sync contacts to a CRM |
| --- | --- | --- | --- |
| General → Target URL | Netlify build hook or Vercel deploy hook URL | Slack incoming webhook or Teams workflow URL | `https://crm.example.com/hooks/xperience` |
| General → Transformer | Pass-through (`kentico.passthrough`) | Your chat transformer (sample: `dancinggoat.chat-message`) | Pass-through, or your own transformer that maps fields with `WebhookPayloadFilter` |
| General → Ordering | One delivery at a time, in order; **Send in batches** on: a burst of publishes becomes fewer builds | One delivery at a time, in order | In order per source object: one slow contact doesn't hold the others |
| Filters → Events | `page.published`, `page.unpublished` (and `content.published` for reusable items) | `form.submitted` | `object.created`, `object.updated` |
| Filters → narrow by | Channels: your website channel | Forms: the contact form | Object types: `om.contact` |
| Authentication | Signing secret; Target authentication: Signature only | Signing secret; Target authentication: Signature only | Signing secret; Target authentication: Bearer token with the CRM's token as Credential |
| Settings | – | Channel, for example `#web-leads` | – |
| Notifications | Web team | Marketing operations | CRM administrators |

Build hook, deploy hook, and chat webhook URLs carry their secret in the URL. Users with View can see target URLs (the call log masks query string values only), so use the target credential when the receiver supports one.

### Set up an incoming webhook

```mermaid
flowchart TD
    A["Incoming webhooks → New incoming webhook<br/>Name, Processor, Processing (Queued or Inline),<br/>Requests per minute, Largest payload.<br/>Leave Enabled off."] --> B["General tab: copy the Endpoint URL<br/>https://site/webhooks/in/{guid}"]
    B --> C["Authentication tab<br/>Standard Webhooks signature (default) → Generate signing secret<br/>or API key header → Generate API key + API key header name<br/>IP allowlist (optional, recommended for API keys)"]
    C --> D["Settings tab<br/>Processor settings (when it has any)"]
    D --> E["Configure the sender:<br/>endpoint URL + secret or key"]
    E --> F["Test console → Call an incoming webhook<br/>signed content, webhook-signature, curl command"]
    F --> G["General tab: Enabled"]
    G --> H["Sender sends a real call"]
    H --> I["Call log tab: Succeeded, Rejected,<br/>Duplicate, Rate limited, Failed"]
```

Two common setups:

| Tab and field | CRM pushes contact changes | Payment or commerce system callback |
| --- | --- | --- |
| General → Processor | `dancinggoat.contact-upsert` sample (creates or updates a contact by email), or your own | Your processor, for example `acme.order-paid` |
| General → Processing | Queued: bulk syncs don't wait for Xperience | Queued; Inline only when the sender needs the result in the response |
| General → Requests per minute | High enough for a full sync | Default |
| Authentication | API key header `X-Api-Key` (the CRM can't sign) + IP allowlist with the CRM's published addresses (API keys have no replay protection) | Standard Webhooks signature (`webhook-id`, `webhook-timestamp`, `webhook-signature`) |
| Settings | **Update existing contacts** off unless the CRM is the source of truth | – |
| Why it works | Duplicate detection uses `X-Request-Id` or `Idempotency-Key` when the CRM sends one | Payment systems retry; the same `webhook-id` is processed once |

### Monitor and replay a blocked delivery

When a delivery fails its last attempt, the webhook is **Blocked**: newer events are stored but not sent, so the receiver never gets them out of order.

```mermaid
sequenceDiagram
    autonumber
    participant S as Sender (background)
    participant T as Target system
    participant X as Xperience data
    participant U as Notified users
    actor A as Administrator
    S->>T: Delivery 41, attempt 8 of 8
    T-->>S: 503 Service Unavailable
    S->>X: Delivery 41 Failed, webhook Blocked, call log row
    S->>U: Webhook blocked email (links use the service domain)
    Note over S,X: Deliveries 42, 43, ... stay Pending
    A->>X: Dashboard → Blocked webhooks → Replay or skip
    A->>X: Call log detail → Replay delivery (or Skip delivery)
    X->>X: Delivery 41 Pending, attempts reset, webhook Active
    S->>T: Delivery 41 (same webhook-id)
    T-->>S: 200 OK
    S->>T: Delivery 42, then 43 in order
```

Replay and skip need the Replay deliveries permission. For incoming calls that reached the dead-letter queue, the call log detail has **Replay call** and the dashboard has **Replay incoming dead letters**.

### Rotate a secret

Rotation keeps the old value working for `SecretRotationWindow` (default 24 hours), so the other system can switch without downtime.

```mermaid
sequenceDiagram
    actor A as Administrator
    participant X as Webhooks (Labs)
    participant R as Other system
    A->>X: Authentication tab → Rotate signing secret → Rotate
    X-->>A: New whsec_... shown once (copy it)
    Note over X: Previous secret valid until the window ends
    X->>R: Outgoing: signed with both (v1,new v1,old)
    R->>X: Incoming: either secret or API key accepted
    A->>R: Put the new value in the other system
    A->>X: Revoke previous now (or wait for the window)
    Note over X: Only the new value works
```

The same flow applies to API keys (**Rotate API key**). Rotations go to the change history as *changed*, never with the value.

### Enable in each environment

A webhook stores the environment it was enabled in. A database copied to QA, or definitions restored through CI/CD, arrive disabled there.

```mermaid
flowchart TD
    A["Webhook definition arrives in QA<br/>(database copy or CI/CD restore)"] --> B{"Enabled in<br/>this environment?"}
    B -- Yes --> C["Active / Enabled"]
    B -- "No: stored environment<br/>differs or is empty" --> D["Listing shows Disabled here:<br/>no events, no sends, endpoint answers 404"]
    D --> E["Row action: Enable in this environment"]
    E --> F{"Secrets<br/>readable?"}
    F -- "Yes: same<br/>SecretEncryptionKey" --> C
    F -- "No: other<br/>environment's key" --> G["Authentication tab:<br/>Regenerate signing secret / API key<br/>and give it to the other system"]
    G --> C
```

## Outgoing pipeline

From an event in Xperience to an HTTP request, in four stages.

### Stage 1: event to delivery row

Event handlers never wait for the network. They check a cached list of enabled webhooks, buffer matching events in memory, and a flush writes them to the database about once a second.

```mermaid
flowchart TD
    A["Event source: object, content item,<br/>page, form, workflow step,<br/>IWebhookEventPublisher"] --> B{"Subscribed?"}
    B -- No --> Z1["Nothing stored"]
    B -- Yes --> C["Collect event data<br/>(sensitive columns left out)"]
    C --> D{"Filters<br/>match?"}
    D -- No --> Z1
    D -- "Yes, per webhook" --> E["Envelope: new msg_ ID, type,<br/>timestamp, data, ordering key"]
    E --> F["In-memory buffer<br/>(per instance)"]
    F -- "flush every 1 s" --> G{"Under the<br/>pending cap?"}
    G -- No --> Z2["Dropped and logged"]
    G -- Yes --> H["Allocate sequence numbers<br/>(OutgoingWebhook row)"]
    H --> I["Insert Delivery rows<br/>(Pending)"]
    I --> J["Enqueue delivery IDs<br/>to the outgoing queue"]
    J -. "enqueue failed" .-> K["Maintenance task requeues<br/>after 5 minutes"]
```

- **Subscribed?** checks a cached list of enabled webhooks for the event type, before any event data is collected.
- **Filters** are the webhook's content types, channels, workspaces, object types (only `AllowedObjectTypes`), and forms. An empty filter matches everything.
- **Pending cap**: a webhook with `MaxPendingDeliveriesPerWebhook` (default 10,000) unfinished deliveries (Pending, Sending, or Failed) gets no more; new events are dropped with a throttled warning. Each instance also buffers at most 20,000 events in memory.
- Disabling or deleting a webhook drops its buffered events on every instance (web farm signal) and marks its unsent deliveries Dropped.

### Stage 2: the sender picks up a message

Each instance runs a background sender (up to `Sender:MaxConcurrentSends` requests at a time). A queue message holds only a delivery ID; the delivery row holds the state.

```mermaid
flowchart TD
    A["Receive messages from the outgoing queue<br/>(hidden for Sender:VisibilityTimeout)"] --> B["Load the Delivery row"]
    B --> C{"Finished?"}
    C -- Yes --> Z1["Complete message<br/>(duplicate or old replay)"]
    C -- No --> D{"Enabled<br/>here?"}
    D -- No --> Z2["Delivery Dropped,<br/>complete message"]
    D -- Yes --> E{"Blocked?"}
    E -- Yes --> Z3["Back to the queue for<br/>BlockedRecheckDelay (1 min)"]
    E -- No --> F{"Due?"}
    F -- No --> Z4["Back to the queue<br/>until NextAttemptWhen"]
    F -- Yes --> G{"Claimed<br/>in order?"}
    G -- No --> Z5["Back to the queue for<br/>ClaimRetryDelay (2 s)"]
    G -- Yes --> H{"Batch?"}
    H -- No --> J["Send one delivery"]
    H -- Yes --> I["Claim up to MaxBatchDeliveries (50)<br/>following Pending deliveries"]
    I --> J2["Send one batched request"]
```

- **Finished**: Succeeded, Failed, Skipped, or Dropped. The message is a duplicate (requeue, batch member) or from an earlier replay.
- **Enabled here**: the webhook exists, is enabled, and was enabled in this environment.
- **Claimed in order**: one SQL update sets `Sending`, `DeliveryClaimedBy`, and `DeliveryClaimedUntil` only when no older delivery of the webhook (or, with **In order per source object**, of the same source object) is unfinished. Two instances never send the same delivery, and strict order allows one request per webhook at a time.
- **Batch**: strict order, **Send in batches** on, and a transformer that supports batching.

### Stage 3: one HTTP request

```mermaid
sequenceDiagram
    participant P as Delivery processor
    participant TR as Transformer
    participant V as URL validator
    participant H as HTTP client
    participant T as Target
    participant L as Call log
    P->>TR: Envelope(s) + webhook settings
    TR-->>P: URL, method, headers, body
    P->>V: Target URL
    V->>V: HTTPS, no user info, AllowedTargetHosts,<br/>DNS lookup, no private or link-local IPs
    V-->>P: Checked IP addresses (or rejected)
    P->>P: Decrypt signing secret(s) and target credential
    P->>P: Headers: webhook-id, webhook-timestamp,<br/>webhook-signature (current + previous during rotation),<br/>credential header
    P->>H: Request, connect only to checked IPs
    Note over H: No redirects, no cookies, no proxy,<br/>per-webhook timeout
    H->>T: POST
    T-->>H: Status, headers, body (first 64 KB kept)
    H-->>P: Result
    P->>L: CallLogInfo row (summary on success,<br/>redacted request and response on failure)
```

- **Timeouts**: each request uses its webhook's timeout (or `Sender:DefaultTimeout`); there is no other client timeout. A slow target holds one of the `Sender:MaxConcurrentSends` slots for that long.
- **webhook-id**: the delivery's message ID (`msg_` + 32 hex characters), the same for every retry. A batch gets `msg_` + the first 16 bytes of a SHA-256 hash over all member IDs (hex), so a different set of members never reuses an ID.
- **Call log redaction**: `Authorization`, `Proxy-Authorization`, `Cookie`, `Set-Cookie`, `webhook-signature`, `X-Api-Key`, and the webhook's own credential header always show `[redacted]` (a fixed list, no option); query string values and the fragment of the URL are masked; bodies are cut to `MaxLoggedBodyBytes`. To redact more, handle `CallLogInfo.TYPEINFO.Events.Insert.Before` and `Update.Before` (incoming claim rows are updated) and change the row before it is saved.

### Stage 4: outcome, retry, and Blocked

```mermaid
flowchart TD
    A["Send result"] --> B{"2xx?"}
    B -- Yes --> C["Deliveries Succeeded,<br/>webhook failure count reset"]
    C --> D["Complete message"]
    D --> E["Queue the next Pending delivery<br/>of the webhook (or source object) now"]
    B -- No --> F["Release batch members,<br/>webhook failure count + 1"]
    F --> G{"Attempts<br/>left?"}
    G -- Yes --> H["Delivery Pending,<br/>NextAttemptWhen = now + backoff<br/>(5 s doubling ±20 %, max 1 h)"]
    H --> I["Message back to the queue<br/>with the same delay"]
    G -- No --> J["Delivery Failed"]
    J --> K["Webhook Blocked<br/>(BlockedDeliveryID = this delivery)"]
    K --> L["Message to the outgoing dead-letter queue"]
    K --> M["Log WEBHOOK_BLOCKED"]
    K --> N["Webhook blocked email<br/>to users on the Notifications tab"]
    N --> O["Administrator: Replay delivery or Skip delivery"]
```

Attempts come from the webhook's **Attempts per delivery**, or `Sender:DefaultMaxAttempts` (8).

### Delivery lifecycle

```mermaid
stateDiagram-v2
    [*] --> Pending: flush
    Pending --> Sending: claimed in order
    Sending --> Pending: failed, attempts left
    Sending --> Succeeded: 2xx
    Sending --> Failed: last attempt failed
    Pending --> Skipped: Skip delivery
    Failed --> Skipped: Skip delivery
    Pending --> Dropped: webhook disabled or deleted
    state Finished {
        Succeeded
        Failed
        Skipped
        Dropped
    }
    Finished --> Pending: Replay delivery
    Finished --> [*]: purged by maintenance
```

- **Replay delivery** works on any finished delivery: attempts start again from 0, and the delivery keeps its message ID and sequence number, so it goes before newer deliveries.
- A Failed delivery blocks its webhook until it is replayed or skipped; the maintenance task never purges a delivery that still blocks.
- Disabling or deleting a webhook also drops its `Sending` and `Failed` deliveries.
- A `Sending` row whose claim expired (the instance stopped) is queued again by the maintenance task.
- The maintenance task purges finished deliveries after `CallLogRetentionDays`, and also Pending deliveries held by a Blocked webhook once they are older than that.

### Outgoing webhook status

```mermaid
stateDiagram-v2
    [*] --> Disabled: created
    Disabled --> Active: Enabled (stores this environment)
    Active --> Disabled: Enabled off
    Active --> Blocked: a delivery failed its last attempt
    Blocked --> Active: Replay delivery or Skip delivery
    Active --> DisabledHere: definition restored or database copied
    Blocked --> DisabledHere: definition restored or database copied
    DisabledHere --> Active: Enable in this environment
    state "Disabled here" as DisabledHere
```

## Incoming pipeline

### Endpoint checks

`POST /webhooks/in/{webhookGuid}` runs the checks below in order; the first failure answers. Cheap checks run before the body is read, so a caller without the credential can't make the site hold large buffers, use up the real sender's rate limit, or fill the call log.

#### Part 1: before the body is read

```mermaid
flowchart TD
    A["POST /webhooks/in/{guid}"] --> B{"Webhook<br/>known?"}
    B -- No --> R404a["404, nothing logged"]
    B -- Yes --> B2{"Enabled<br/>here?"}
    B2 -- No --> R404b["404"]
    B2 -- Yes --> C{"IP allowed?"}
    C -- No --> R403["403"]
    C -- Yes --> D{"Headers OK?"}
    D -- No --> R401a["401"]
    D -- "Yes, API key<br/>(authenticated)" --> K{"Webhook<br/>under limit?"}
    K -- No --> R429k["429 + Retry-After"]
    K -- Yes --> E{"Content-Length<br/>OK?"}
    D -- "Yes, signature" --> E
    E -- No --> R413a["413"]
    E -- "Yes, API key" --> P2["Part 2"]
    E -- "Yes, signature" --> F{"Client IP<br/>under limit?"}
    F -- No --> R429a["429 + Retry-After"]
    F -- Yes --> P2
```

- **IP allowed**: the client address is in the webhook's IP allowlist, or the list is empty.
- **Headers OK**: signature webhooks need `webhook-id`, a `webhook-timestamp` within `Incoming:TimestampTolerance` (5 minutes), and a `webhook-signature`. API key webhooks need the right key in the key header; they are authenticated here, so their per-webhook rate limit comes next.
- **Content-Length OK**: not more than the webhook's **Largest payload**, or `Incoming:MaxPayloadBytes` (1 MB).
- **Client IP under limit**: `Incoming:UnauthenticatedRateLimitPerMinute` (120; `0` turns it off) calls per minute from one client address that are not authenticated yet. Per instance; IPv6 addresses count per /64. A call gives its count back when its signature turns out valid, so only failed attempts use up the budget.

#### Part 2: body, authentication, duplicates

```mermaid
flowchart TD
    A["Read the body:<br/>small buffer that grows,<br/>size limit, BodyReadTimeout"] --> B{"Body OK?"}
    B -- "Too large" --> R413["413"]
    B -- "Too slow" --> R408["408"]
    B -- "Broken" --> R400["400"]
    B -- "Yes, API key" --> E
    B -- "Yes, signature" --> C{"Signature<br/>valid?"}
    C -- No --> R401["401"]
    C -- Yes --> D{"Webhook<br/>under limit?"}
    D -- No --> R429["429 + Retry-After"]
    D -- Yes --> E{"Message ID<br/>claimed?"}
    E -- "Already accepted" --> R200["200 duplicate: true"]
    E -- "Being handled" --> R409["409"]
    E -- Yes --> F{"Processor<br/>registered?"}
    F -- No --> R503["503"]
    F -- Yes --> G{"Mode"}
    G -- Queued --> Q["Enqueue, 202 messageId"]
    G -- Inline --> I["Run the processor,<br/>return its response"]
```

- **Body OK**: read within the size limit and `Incoming:BodyReadTimeout` (30 s); a body the server can't read (for example cut off) gets 400.
- **Signature valid**: HMAC-SHA256 over `{id}.{timestamp}.{body}` matches the current signing secret or, during a rotation, the previous one (constant-time compare).
- **Webhook under limit**: the webhook's **Requests per minute**, or `Incoming:DefaultRateLimitPerMinute` (600), per instance. Only authenticated calls count, so failed attempts can't use up the real sender's budget. It does not use the client address.
- **Message ID claimed**: see [Duplicate claim](#duplicate-claim). Without a message ID (`webhook-id`, or for API key webhooks the first header from `Incoming:DeliveryIdHeaders`) every call is processed.

The client address is `HttpContext.Connection.RemoteIpAddress`; only the IP allowlist and the client IP limit use it. Behind a proxy or CDN, call `app.UseForwardedHeaders()` (with your proxies in `KnownProxies` / `KnownNetworks`) before `app.UseKentico()`; see [Configure ASP.NET Core to work with proxy servers and load balancers](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/proxy-load-balancer). Don't set `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` unless only your proxy can reach the site: it trusts `X-Forwarded-For` from anyone, so the IP allowlist could be passed with a forged header.

What each call leaves in the call log:

| Call | Call log | Webhook's last call |
| --- | --- | --- |
| Unknown webhook GUID | Nothing | – |
| Rejected before authentication (disabled 404, 403, 401, 413, 408, 400, client IP 429) | Summary row without headers or body, at most one per webhook and reason per minute on each instance; the next row says how many calls were not logged | Not updated |
| Rate limited or duplicate after authentication | Summary row | Updated |
| Accepted, processed, or failed after authentication | Full row; credential headers redacted, body truncated | Updated |

For API key webhooks authentication completes at the header check, so later rejects of a valid key (413, 408, 400) count as authenticated.

### Duplicate claim

Duplicate detection works across instances. The claim is the call's own call log row:

```mermaid
sequenceDiagram
    participant E as Endpoint (any instance)
    participant M as In-flight list (this instance)
    participant L as Call log table
    E->>M: Message ID already running here?
    alt Yes
        E-->>E: 409
    else No
        E->>L: Insert row, status Processing<br/>(unique index on webhook + message ID)
        alt Insert wins
            Note over E: Process the call
            E->>L: Update the row to its final status
        else Succeeded row exists
            E-->>E: 200 duplicate: true
        else Processing row exists
            E-->>E: 409
        end
    end
```

- The unique filtered index `IX_KenticoLabsWebhooks_CallLog_Incoming_Claim` covers incoming endpoint rows (method `POST`) with a message ID and status Processing or Succeeded, so only one such row can exist per webhook and message ID.
- The final status updates the claim row (through `IInfoProvider<CallLogInfo>`, so `Update.Before` handlers run). Succeeded keeps the message ID taken; any other status (rejected, failed, timed out) frees it, so the sender's retry is processed.
- A Processing row older than `Incoming:ProcessorTimeout` + 5 minutes is from an instance that stopped mid-call: the next call with the message ID marks it Failed and claims the ID again.
- A queued call is Succeeded once it is in the queue, so a retry of the sender is a duplicate even when the processor later fails; replay it from the dead-letter queue instead.

### Queued and inline processing

```mermaid
sequenceDiagram
    autonumber
    participant S as Sender (CRM)
    participant E as Endpoint
    participant Q as Incoming queue
    participant B as Blob container
    participant W as Worker (background)
    participant P as Processor
    participant L as Call log
    S->>E: POST body + headers
    E->>L: Checks, then claim: insert row (Processing)
    alt Body over LargeBodyThresholdBytes (Azure only)
        E->>B: Upload body
        E->>Q: Message with blob name
    else
        E->>Q: Message with body (base64)
    end
    E->>L: Update the row: Succeeded (queued)
    E-->>S: 202 messageId
    W->>Q: Receive (hidden for VisibilityTimeout)
    W->>B: Download body (when in a blob)
    W->>P: ProcessAsync(context, token)
    P-->>W: Success, Rejected, or RetryLater
    W->>L: Row: method QUEUE, attempt n
    W->>Q: Complete, or back with backoff, or dead letter
```

- **Inline**: the endpoint runs the processor during the request and its result is the response: `Success` → its status and body, `Rejected` → its 4xx status and `{"error": reason}` (the reason goes to the sender as written), `RetryLater` or timeout → 503, exception → 500.
- Processors run in their own DI scope with `Incoming:ProcessorTimeout` (30 s) and must honour the cancellation token. At the timeout the call is answered (inline: 503, which frees the message ID, so a retry may run on another instance) or retried (queued), but a processor that ignores the token keeps running: its scope and its slot (inline: the message ID on this instance; queued: a worker slot) are held until it ends.
- Processors never see `Authorization`, `Proxy-Authorization`, `Cookie`, or the API key header, in queued and inline mode alike.

### Queued worker

```mermaid
flowchart TD
    A["Receive from the incoming queue<br/>(up to Incoming:MaxConcurrentProcessing)"] --> B{"Enabled<br/>here?"}
    B -- No --> Z1["Call log Failed (dropped),<br/>delete blob, complete message"]
    B -- Yes --> C{"Body<br/>found?"}
    C -- "No: blob missing" --> Z2["Dead letter"]
    C -- Yes --> D["Run the processor"]
    D --> E{"Result"}
    E -- "Success" --> F["Call log Succeeded,<br/>delete blob, complete message"]
    E -- "Rejected" --> G["Call log Rejected,<br/>delete blob, complete message"]
    E -- "RetryLater, exception,<br/>or timeout" --> H{"Attempts<br/>left?"}
    H -- Yes --> I["Call log Failed,<br/>back to the queue after backoff<br/>(10 s doubling, max 10 min,<br/>or the processor's delay)"]
    H -- No --> J["Call log Failed,<br/>message to the incoming dead-letter queue<br/>(blob kept)"]
    J --> K["Replay call or<br/>Replay incoming dead letters"]
    K -- "re-enqueued, attempt count starts again" --> A
```

A call gets `Incoming:MaxAttempts` (5) attempts. Its body blob stays while it is in the dead-letter queue, so it can be replayed until the maintenance task deletes old dead letters.

## Queues and Azure Storage

### Which transport

```mermaid
flowchart TD
    A["KenticoLabsWebhooks:Transport"] -- "Auto (default)" --> B{"Storage<br/>account?"}
    B -- Yes --> AZ["Azure Storage Queues<br/>+ blob container"]
    B -- No --> DB["Database table<br/>KenticoLabsWebhooks_QueueMessage<br/>(dashboard warns)"]
    A -- AzureStorageQueue --> C{"Storage<br/>account?"}
    C -- Yes --> AZ
    C -- No --> X["Startup fails"]
    A -- Database --> DB
    A -- Custom --> CU["Your IWebhookOutbox<br/>and IWebhookInbox"]
```

**Storage account** means `CMSAzureAccountName` and `CMSAzureSharedKey` are set (plus `CMSAzureQueueEndPoint` / `CMSAzureBlobEndPoint` for other endpoints); SaaS sets them in every environment. The `TRANSPORT` log entry and the dashboard show the transport in use and why.

### What lives in the storage account

Names come from `QueueNamePrefix` (default `kentico-labs-webhooks`). Each environment needs its own storage account; sharing one between environments is not supported, because they would take each other's messages.

```mermaid
flowchart TB
    subgraph OUT["Outgoing"]
        direction LR
        P1["Buffer flush, replay,<br/>maintenance requeue"] -- "delivery ID" --> Q1[["queue<br/>kentico-labs-webhooks-outgoing"]]
        Q1 --> S1["Sender"]
        S1 -- "last attempt failed" --> D1[["queue<br/>kentico-labs-webhooks-outgoing-dead-letter"]]
    end
    subgraph IN["Incoming"]
        direction LR
        E1["Endpoint"] -- "call JSON" --> Q2[["queue<br/>kentico-labs-webhooks-incoming"]]
        E1 -- "body over 48 KB" --> B1[("blob container<br/>kentico-labs-webhooks-incoming")]
        Q2 --> W1["Worker"]
        B1 -. "read body" .-> W1
        W1 -- "out of attempts" --> D2[["queue<br/>kentico-labs-webhooks-incoming-dead-letter"]]
    end
    OUT ~~~ IN
```

Blobs are named `{webhookGuid}/{yyyyMMdd}/{random}`. A body also goes to a blob when the message would not fit an Azure queue message (64 KB). **Replay call** moves an incoming dead letter back to the incoming queue; an outgoing dead letter is not replayed from the queue: **Replay delivery** resets the `Delivery` row and enqueues its ID again, and the maintenance task deletes the stale dead letter. A message whose handling throws unexpected errors 10 times (`Sender:MaxDequeueCount`) also goes to the dead-letter queue.

Message bodies:

| Queue | Body |
| --- | --- |
| `-outgoing` | The delivery ID as text, for example `1234`. Everything else is in the `Delivery` row. |
| `-incoming` | JSON: `version`, `webhookId`, `webhookGuid`, `messageId`, `timestamp`, `receivedWhen`, `contentType`, `headers` (without credential headers), and either `body` (base64) or `blobName`, plus `bodyLength`. |
| `-dead-letter` | JSON: the original `body`, the `reason`, `dequeueCount`, and `deadLetteredWhen`. |

The library creates the queues and the container at startup (and again on first use if storage was not reachable). Messages never expire. The maintenance task deletes old dead letters and blobs; it looks at a limited number of blobs per run, so also add an Azure Storage lifecycle rule that deletes old blobs in the `-incoming` container.

Anyone who can write to the storage account (or, with the database transport, to the queue table) can add queued incoming calls that skip the endpoint checks. Treat the storage key and database write access like the signing secrets.

### Receive, lease, and give back

Both transports work the same way: a received message is hidden, not removed, until the receiver says what happened.

```mermaid
sequenceDiagram
    participant R as Sender or worker
    participant Q as Queue
    participant D as Dead-letter queue
    R->>Q: Receive (visibility timeout, 2 min)
    Q-->>R: Message, receipt, DequeueCount
    Note over Q: Hidden from other instances
    alt Handled
        R->>Q: Complete (delete with receipt)
    else Retry later
        R->>Q: Abandon (visible again after delay)
    else Gave up
        R->>D: Send dead letter
        R->>Q: Delete with receipt
    else Instance stops
        Note over Q: Visible again after the timeout,<br/>DequeueCount + 1
    end
```

Delivery is at least once: a message can come back after a crash, so outgoing receivers deduplicate on `webhook-id` and incoming processors must be idempotent.

### Database transport

The database transport stores the same messages in `KenticoLabsWebhooks_QueueMessage`:

| Operation | Azure Storage Queues | Database table |
| --- | --- | --- |
| Enqueue | `SendMessage`, optional visibility delay | Insert a row: `QueueMessageQueueName`, `QueueMessageBody`, `QueueMessageVisibleAfter` |
| Receive | `ReceiveMessages` (max 32), pop receipt | One `UPDATE ... OUTPUT` with `READPAST`: moves `VisibleAfter` to now + timeout, new `QueueMessagePopReceipt` GUID, `DequeueCount` + 1 |
| Complete | Delete with the pop receipt | Delete the row when the receipt matches |
| Abandon | Update the visibility timeout | Set `VisibleAfter`, clear the receipt |
| Dead letter | Send to `-dead-letter`, delete the original | Rename the row's queue to `...-dead-letter` and wrap the body |
| Large incoming bodies | Blob container | Body stays in the row |
| Counts on the dashboard | Approximate | Exact |

Switching transports does not move messages. Pending deliveries are safe (they live in the `Delivery` table and the maintenance task queues them again); drain queued incoming calls and dead letters first.

## Data model

The library adds six object types (module `CMS.Labs.Webhooks`, tables `KenticoLabsWebhooks_*`). There are no database foreign keys; the lines below are the logical links. Only the two webhook definitions take part in CI/CD, without secrets, runtime state, or the enabled environment.

```mermaid
erDiagram
    OUTGOING_WEBHOOK ||--o{ DELIVERY : "has"
    OUTGOING_WEBHOOK |o--o| DELIVERY : "blocked by"
    OUTGOING_WEBHOOK ||--o{ CALL_LOG : "outgoing calls"
    INCOMING_WEBHOOK ||--o{ CALL_LOG : "incoming calls"
    DELIVERY ||--o{ CALL_LOG : "one row per attempt"
    OUTGOING_WEBHOOK ||--o{ CHANGE_HISTORY : "changes"
    INCOMING_WEBHOOK ||--o{ CHANGE_HISTORY : "changes"
    DELIVERY ||--o{ QUEUE_MESSAGE : "ID in body (Database transport)"

    OUTGOING_WEBHOOK {
        int OutgoingWebhookID PK
        guid OutgoingWebhookGUID
        string OutgoingWebhookCodeName
        string OutgoingWebhookTargetUrl
        bool OutgoingWebhookEnabled
        string OutgoingWebhookEnabledEnvironment
        string OutgoingWebhookEventTypes "JSON array, plus filter columns"
        string OutgoingWebhookTransformerCodeName
        string OutgoingWebhookSigningSecret "encrypted, current and previous"
        string OutgoingWebhookTargetCredential "encrypted"
        string OutgoingWebhookStatus "Active or Blocked"
        int OutgoingWebhookBlockedDeliveryID
        long OutgoingWebhookNextSequenceNumber
    }
    DELIVERY {
        int DeliveryID PK
        int DeliveryOutgoingWebhookID FK
        string DeliveryMessageID "webhook-id"
        string DeliveryEnvelopeJson
        long DeliverySequenceNumber
        string DeliveryOrderingKey
        string DeliveryStatus
        int DeliveryAttemptCount
        datetime DeliveryNextAttemptWhen
        string DeliveryClaimedBy
        datetime DeliveryClaimedUntil
    }
    INCOMING_WEBHOOK {
        int IncomingWebhookID PK
        guid IncomingWebhookGUID "endpoint URL"
        string IncomingWebhookCodeName
        bool IncomingWebhookEnabled
        string IncomingWebhookEnabledEnvironment
        string IncomingWebhookProcessorCodeName
        string IncomingWebhookProcessingMode "Queued or Inline"
        string IncomingWebhookAuthType "StandardWebhooks or ApiKey"
        string IncomingWebhookSigningSecret "encrypted"
        string IncomingWebhookApiKeyHash "SHA-256"
        string IncomingWebhookIpAllowlist
        string IncomingWebhookLastCallStatus
    }
    CALL_LOG {
        int CallLogID PK
        string CallLogDirection "Incoming or Outgoing"
        int CallLogWebhookID
        int CallLogDeliveryID
        string CallLogMessageID
        int CallLogAttemptNumber
        string CallLogStatus "Processing while an incoming call is handled"
        int CallLogHttpStatusCode
        string CallLogRequestHeaders "redacted, failures only"
        string CallLogRequestBody "truncated, failures only"
        datetime CallLogCreatedWhen
    }
    CHANGE_HISTORY {
        int ChangeHistoryID PK
        string ChangeHistoryWebhookType
        int ChangeHistoryWebhookID
        string ChangeHistoryUserName
        string ChangeHistoryAction
        string ChangeHistoryChangesJson "secrets only as changed"
        datetime ChangeHistoryCreatedWhen
    }
    QUEUE_MESSAGE {
        int QueueMessageID PK
        string QueueMessageQueueName
        string QueueMessageBody
        datetime QueueMessageVisibleAfter
        int QueueMessageDequeueCount
        guid QueueMessagePopReceipt
    }
```

`CallLogWebhookID` points to an outgoing or incoming webhook depending on `CallLogDirection`. Incoming duplicates are claimed in the call log itself (status Processing, unique filtered index on webhook + message ID, see [Duplicate claim](#duplicate-claim)), so they are detected while the accepted row is kept (`CallLogRetentionDays`).

### Which step reads and writes which type

R = reads, W = writes (insert, update, or delete). With the Azure transport the queue message steps use the Azure queues instead of the table.

| Step | Outgoing webhook | Incoming webhook | Delivery | Call log | Change history | Queue message |
| --- | --- | --- | --- | --- | --- | --- |
| Admin: create, edit, enable, secrets | W | W | | | W (object events) | |
| Event source: match subscriptions | R (cached) | | | | | |
| Buffer flush | W (next sequence number) | | W (insert Pending) | | | W (Database transport) |
| Sender: claim and send | R, W (failure count, last delivery, Blocked) | | R, W (Sending, Succeeded, Pending, Failed) | W | | R, W (Database transport) |
| Incoming endpoint | | R (cached), W (last call) | | W (claim row inserted as Processing, then updated; throttled reject rows) | | W (queued, Database transport) |
| Incoming worker | | R (cached), W (last call) | | W | | R, W (Database transport) |
| Test console send | R | | | W (row shown in the console) | | |
| Replay delivery / Skip delivery | W (Active again) | | W (Pending or Skipped) | R | | W (Database transport) |
| Replay call (dead letter) | | | | R | | W (Database transport) |
| Dashboard | R | R | R (pending counts) | R (charts) | | R (counts, Database transport) |
| Maintenance task | R | | R (stalled heads to requeue), W (purge finished deliveries and blocked backlog) | W (purge) | W (purge) | W (purge dead letters and leftovers, Database transport) |
| CI/CD | R, W (definition only) | R, W (definition only) | | | | |
