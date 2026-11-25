
# Xperience Webhooks Extension: High-Level Plan
 · 
## Summary
The extension adds a Webhooks application to the Xperience admin UI. Administrators register incoming endpoints and outgoing subscriptions there. Developers register C# processors and transformers that decide what each webhook does with its data. Every webhook change and every call is logged.
- 
Incoming: an external service calls an Xperience endpoint; a registered processor handles the payload (for example, creates a form record or updates a contact).
- 
Outgoing: something changes in Xperience; a registered transformer shapes the payload for the target service, and the extension sends it.
- 
Personas: administrators and developers only. Marketers do not see or use it.
- 
Hosting: works in SaaS and self-hosted deployments with no external dependency such as Zapier.
- 
Names: Xperience by Kentico Labs: Webhooks (full list under Naming), package `Kentico.Xperience.Labs.Webhooks.Admin`, admin app "Webhooks (Labs)" under Development. It ships as a Labs project, following the naming used for Simple Stats and File Explorer. It does not replace the Zapier extension.
## Naming
Names follow Simple Stats and the other Labs extensions: one project and one package, suffixed with Admin.
 | 
Item | 
Name | 
Follows
 | 
GitHub repo | 
`Kentico/xperience-by-kentico-webhooks` | 
`xperience-by-kentico-simple-stats`
 | 
Repo title | 
Xperience by Kentico Labs: Webhooks | 
Xperience by Kentico Labs: Simple Stats
 | 
Solution | 
`Kentico.Xperience.Labs.Webhooks.slnx` | 
`Kentico.Xperience.Labs.SimpleStats.slnx`
 | 
Package | 
`Kentico.Xperience.Labs.Webhooks.Admin` | 
`Kentico.Xperience.Labs.SimpleStats.Admin`
 | 
Namespaces | 
`Kentico.Xperience.Labs.Webhooks``.Admin`, `Kentico.Xperience.Labs.Webhooks.Admin.UIPages` | 
`Kentico.Xperience.Labs.SimpleStats.Admin.UIPages`
 | 
Admin application | 
Webhooks (Labs), Development category | 
Simple Stats (Labs); the "(Labs)" suffix on every Labs nav item
 | 
Custom permissions | 
`Webhooks.ManageSecrets`, `Webhooks.Replay` | 
`SimpleStats.Export`
 | 
Registration | 
`builder.Services.AddKenticoLabsWebhooks()` | 
`AddKenticoZapier()`; Simple Stats needs none, but processors and transformers do
 | 
Config section | 
`KenticoLabsWebhooks` | 
Matches the registration method
 | 
Object types | 
`kenticolabswebhooks.incomingwebhook`, `.outgoingwebhook`, `.delivery`, `.changehistory` | 
Prefix from the package name
 | 
Queues and container | 
`kentico-labs-webhooks-outgoing`, `kentico-labs-webhooks-incoming`, each with `-dead-letter` | 
Prefix from the package name
 | 
Notification | 
Webhook blocked, code name `KenticoLabsWebhooks_WebhookBlocked` | 
Prefix from the package name
 | 
Example project | 
`examples/DancingGoat` | 
Simple Stats and Zapier
 | 
Repo topics | 
`xperience-by-kentico`, `xperience-by-kentico-labs` | 
Simple Stats
One package: everything ships in `Kentico.Xperience.Labs.Webhooks.Admin`, including the runtime parts (incoming endpoint, event handlers, queues, background services), like the other Labs extensions. Very few customers deploy without the administration, so that setup is not supported. Developers' processor and transformer projects reference the same package.
`AddKenticoLabsWebhooks` keeps "Labs" in the method name so it never collides with a future product feature or another library's `AddKenticoWebhooks`.
## Context from existing repos
The three repos show that everything this extension needs (custom data, API endpoints, admin listing and edit pages, custom React pages) is already done in shipped Kentico extensions.
 | 
Repo | 
What it shows | 
What to reuse or change
 | 
Zapier | 
Outgoing triggers for workflow step changes, new event log entries, and form submissions. One incoming action: insert a form record. Auth is a single API key per application, shown once. Triggers are created and deleted from the Zapier side; the admin UI only lists them. Allowed object types are set in `appsettings.json`. | 
Reuse the event hooks and the show-once key pattern. Replace the single global key with one secret per webhook. Let admins create and edit webhooks in Xperience instead of only listing them. Remove the Zapier REST hook contract.
 | 
Admin Design Components | 
Reference source, stories, and design tokens for `@kentico/xperience-admin-components`, plus a copy-on-demand fallback. Examples include Virtual Inbox and Component Registry. | 
Use packaged components and tokens for the custom pages (call log viewer, test console). Copy a component only if the package does not cover the need.
 | 
Simple Stats | 
A Labs admin extension with charts and filterable tables, packaged as `Kentico.Xperience.Labs.SimpleStats.Admin`, targeting Xperience 31.9.0 and ASP.NET Core 10. | 
Copy its project layout, packaging, CI, and AGENTS.md setup. Reuse its chart and table approach for a webhook activity dashboard.
## Architecture overview
Incoming calls run left to right along the top; outgoing events run right to left along the bottom. Both paths write to the same call log, which admins read in the Webhooks (Labs) application.
## Incoming webhooks
Each incoming webhook gets its own URL, its own secret, and one assigned processor. The extension checks the request, logs it, and hands the payload to the processor.
- 
Endpoint: one ASP.NET Core route, for example `POST /webhooks/in/{webhookGuid}`. The GUID is not the security boundary, but it keeps URLs hard to guess.
- 
Checks, in order: webhook exists and is enabled; payload size limit; rate limit (ASP.NET Core rate limiter, per webhook); authentication.
- 
Authentication options (chosen per webhook):
- 
Standard Webhooks signature verification (`webhook-id`, `webhook-timestamp`, `webhook-signature`) with a timestamp window to block replays. Default option.
- 
Static API key in a header, for services that cannot sign.
- 
Optional IP allowlist as an extra check, not a replacement.
- 
Idempotency: store the `webhook-id` (or the sender's own delivery ID) and skip duplicates.
- 
Hand-off: the processor runs either inline (quick, low-volume work, returns its result as the HTTP response) or queued (put it on the durable queue, with large bodies in blob storage as in the Community Portal pattern, return `202 Accepted`, and let the same background worker process it). Queued is the recommended default.
- 
High-volume senders: the inbox sits behind the same transport interface as the outbox. For bulk sources (for example, a Power Automate flow sending a large batch of Dynamics leads) a developer can route the endpoint into their own queue. The docs ship patterns for both setups.
- 
Logging: every request is written to the call log, including rejected ones, with headers and body redacted per webhook settings.
The endpoint does not use admin cookie authentication. External services cannot sign in, so the per-webhook secret is the only credential.
## Outgoing webhooks
Outgoing delivery uses an outbox table in the Xperience database. Event handlers only write a row; a separate dispatcher sends it. This keeps saves in the admin fast and survives restarts and multiple instances.
- 
Event sources: the extension subscribes to Xperience global events: object insert, update, delete via `IInfoObjectEventHandler` (this covers contacts, recipient list membership, and event log entries); content and page publish, unpublish, delete via content event handlers; form submissions (`BizFormItemEvents`); workflow step moves. Developers can also raise custom events from their own code.
- 
Filters: start minimal. Content webhooks filter by content type and by channel or workspace. Object webhooks filter by object type, form webhooks by form. Workflow step and published-state conditions come later. The list of allowed object types stays in configuration, as in the Zapier extension.
- 
Filter at the source: handlers check a cached list of active subscriptions before writing anything. Events that match no webhook cost no database write. This matters for high-volume sources such as cascade publishing.
- 
Queue: for each matching webhook, create a delivery (see the pipeline below) with a Standard Webhooks message (ID, type, timestamp, data), a per-webhook sequence number, and an ordering key.
- 
Transform: the dispatcher runs the webhook's assigned transformer, which builds the final URL, headers, and body for the target service.
- 
Send: `HttpClient` from `IHttpClientFactory`, with a timeout per webhook, signed with the Standard Webhooks headers.
- 
Retry: exponential backoff up to a max attempt count. After the last attempt the delivery is marked failed and can be replayed from the admin UI.
- 
Logging: each attempt writes to the call log with status code, duration, and redacted request and response.
### Delivery pipeline
- 
In-memory buffer: event handlers add deliveries to a `ThreadQueueWorker` and return right away. The Lucene integration uses the same pattern.
- 
Flush: every 1 to 2 seconds the worker processes the batch (`ProcessItems`): it bulk-inserts delivery records (status, sequence number, ordering key) into the database and sends the delivery IDs to the durable queue.
- 
Send: a background service on each instance reads the durable queue, checks ordering, transforms, signs, sends, and updates the delivery record. Failed messages move to a dead-letter queue after the last retry. The Community Portal support request processor follows this pattern with `ApplicationLifecycleBackgroundService` and Azure Storage Queues.
- 
Cleanup: a scheduled task every 5 minutes requeues stalled deliveries and purges old log rows.
`ThreadQueueWorker` is in memory and one per instance. Deliveries still in the buffer are lost if the process stops before a flush. Keep the flush interval short and flush on application shutdown. This is an accepted trade-off for a Labs project.
Web farm tasks: Lucene uses web farm tasks to replay index changes on every instance, because each instance keeps its own local index. It turns them off when indexes are on shared storage. After the buffer flushes, webhook deliveries are in the same position as shared storage: every instance in an environment uses the same storage account (AccountInfo.CurrentAccount) and a fixed queue name, so they all share one queue. Before the flush, a delivery exists only on the instance that raised it, which is the instance that should flush it. Either way, deliveries must not be replicated, or each instance would send them again. Web farm tasks are used only for control signals that change in-memory state on every instance:
- 
a webhook is disabled, deleted, or Blocked, so each instance drops buffered deliveries for it;
- 
an administrator selects flush now in the test console;
- 
the buffer settings change (flush interval, batch size).
The cached list of active subscriptions and decrypted secrets use cache dependencies on the webhook objects, which Xperience already clears on every instance.
Durable queue: Azure Storage Queues by default, since they are available in SaaS. The storage account comes from AccountInfo.CurrentAccount in Kentico.Xperience.AzureStorage, which SaaS provides automatically, the same way the Community Portal's AzureStorageClientFactory gets it. No extra configuration is needed. A received message is hidden for a visibility timeout and deleted only after a successful send, so several instances can read one queue safely. Delivery is at least once; receivers dedupe on `webhook-id`. A database-table transport covers local development and hosting without Azure, and developers can plug in another queue.
Queue ownership: Xperience does not use Storage Queues today, so the extension defines its own and creates them at startup with `CreateIfNotExists`: `kentico-``labs-``webhooks-outgoing`, `kentico-``labs-``webhooks-incoming`, and a `-dead-letter` queue for each, plus a blob container for large incoming bodies. The `kentico-``labs-``webhooks` prefix is configurable in case a project already uses those names.
Ordering: strict order per webhook is the default. Example: a content item links to another item that was never published. If the receiver gets the linking item first, it may show a broken reference. So no event for a webhook is sent until every older event for that webhook has been delivered.
- 
How: before sending, the sender claims the delivery with a conditional database update that only succeeds when no older delivery for the same webhook is still pending. Only one instance can send for a given webhook at a time. A message that loses the claim goes back on the queue with a short delay.
- 
Failure: if a delivery fails its last retry, the webhook pauses and shows as Blocked in the admin UI. An administrator replays or skips the failed delivery to unblock it.
- 
Throughput cost: only one request per webhook is in flight at a time. At about 200 ms per call that is roughly 5 calls per second, so batching is how a busy webhook keeps up.
- 
Limit: order follows the sequence number assigned when the in-memory buffer flushes. Events raised on different instances within the same 1 to 2 second flush window can be ordered by flush time instead of the exact moment they happened.
- 
Option: per source object ordering stays available for webhooks that need more throughput and can accept order only within each item.
Blocked notifications: when a webhook becomes Blocked, the extension writes an event log entry, shows the webhook as Blocked in the webhook list and on the dashboard, and sends a custom notification email.
- 
Notification: the extension adds a "Webhook blocked" notification to the Notifications application if it is missing, so administrators can edit its subject and content like any other notification.
- 
Placeholders: webhook name, failed delivery ID, last error, attempt count, and a link to the call log entry, registered with `NotificationEmailPlaceholderConfigurationStore`.
- 
Recipients: each outgoing webhook has a "Notify when blocked" user selector. The extension builds one message per user with `INotificationEmailMessageProvider.CreateEmailMessage` and sends it with `IEmailService`.
- 
Sending domain: notifications need a sending domain for system emails. SaaS configures it automatically; other hosting must set it up.
Volume: defaults are sized for 10 events per second, about 36,000 per hour or 864,000 per day. At that rate the call log grows fast, so successful calls keep a summary row and only failures keep the full redacted request and response. Batching (all ready events for a webhook in one request) is on by default when the transformer supports it, because strict ordering allows only one request per webhook at a time.
## Developer extensibility
Developers write processors and transformers in C# and register them at startup. Administrators then pick one from a dropdown when they create a webhook. Admins cannot write code in the UI.`<("acme.crm-lead")
    .AddOutgoingTransformer]]><("acme.slack")
    .AddOutgoingTransformer]]><("acme.partner-feed");]]>
- 
`IIncomingWebhookProcessor`: receives the verified request (headers, body, webhook settings) and returns a result (success, rejected, retry later). Example: map a CRM lead to a contact and form record.
- 
`IOutgoingWebhookTransformer`: receives the event envelope and returns the outgoing request (URL, method, headers, body). Example: turn a page publish into a Slack message, or strip and hash email addresses before sending to a partner.
- 
Settings per processor or transformer: each one can declare a small settings model that renders as extra fields on the webhook edit page (for example, a target Slack channel).
- 
Built-in defaults: a pass-through JSON transformer and a field allowlist and redaction helper, so simple cases need no custom code and obfuscation is easy to add.
- 
Custom events: an `IWebhookEventPublisher` service lets developers raise their own events (for example, "order shipped") that outgoing webhooks can subscribe to.
Transports: `IWebhookOutbox` and `IWebhookInbox` default to Azure Storage Queues, with a database-table option for local development and hosting without Azure. Developers can replace either one with Azure Service Bus or another queue, without changing processors, transformers, or admin configuration.
Choosing a transport: one setting, `Kentico``Labs``Webhooks:Transport` in appsettings or the options callback, so it can differ per environment.`
{
    o.Transport = WebhookTransport.Auto; // default
});]]>
- 
Auto (default): Azure Storage Queues when Xperience has an Azure storage account configured, which is always true in SaaS; otherwise the database table. The chosen transport is written to the event log at startup and shown on the dashboard, so a silent fallback is easy to spot.
- 
AzureStorageQueue: fails at startup if no storage account is configured, instead of falling back. Recommended for SaaS once a project is set up.
- 
Database: for private hosting without Azure storage.
- 
Custom: register your own `IWebhookOutbox` and `IWebhookInbox`.
Switching transports while deliveries are pending needs the old queue drained first; the dashboard shows pending counts per transport.
Auto checks the standard Xperience storage keys that `AccountInfo.CurrentAccount` reads: `CMSAzureAccountName`, `CMSAzureSharedKey`, and `CMSAzureQueueEndPoint` (plus `CMSAzureBlobEndPoint` for large incoming bodies). Locally and in CI the same keys point at Azurite, as in the Community Portal's appsettings.CI.json, so tests run the same code path as SaaS, where Kentico populates these keys for each environment.
The interface names above are placeholders for planning, not existing APIs.
## Security
Secrets are per webhook, never shown twice, and never written to logs. Everything else follows from that.
 | 
Area | 
Approach
 | 
Secret storage | 
Default: secrets are generated in the admin UI and stored in the database, the same model headless channels use for their API keys. Incoming API keys are stored as hashes and compared by hash, the same way Xperience checks GraphQL bearer tokens. Signing secrets and outgoing credentials need the original value, so they are encrypted with ASP.NET Data Protection (DPAPI) using a key from a shared appsettings value, similar to CMSHashStringSalt. Optional: a config reference to `appsettings.{Environment}.json` for teams that want a secret outside the database.
 | 
Secret format | 
Standard Webhooks format (`whsec_` prefix).
 | 
Secret display | 
Generated secrets are shown once at creation or rotation, like the Zapier API key.
 | 
Rotation | 
Two active secrets during a rotation window. Standard Webhooks allows several space-separated signatures in one header, so both can be sent and checked without downtime.
 | 
Incoming auth | 
Standard Webhooks signature with timestamp window by default; API key header as a fallback; optional IP allowlist. Constant-time comparison for all checks.
 | 
Outgoing auth | 
Sign every request with Standard Webhooks headers. Store target credentials (bearer token, basic auth, custom header) as encrypted secrets. SaaS outbound IPs are not published, so receivers must verify signatures instead of allowlisting IPs.
 | 
Outbound URL rules | 
HTTPS only in non-local environments. Block private, loopback, and link-local addresses to prevent server-side request forgery. Optional host allowlist in configuration.
 | 
Data exposure | 
Outgoing payloads default to an allowlist of fields. Call logs redact configured headers and fields and truncate bodies.
 | 
Admin access | 
Global application (not workspace-scoped). Standard View, Create, Update, Delete permissions, plus separate permissions for managing secrets and replaying deliveries.
 | 
Abuse limits | 
Rate limit and payload size limit per incoming webhook; max concurrent outgoing sends.
## Auditing
The extension keeps two separate records: who changed a webhook, and every call made or received. Both are custom module classes in the Xperience database.
 | 
Data | 
Holds | 
Retention
 | 
Incoming webhook | 
Name, GUID, enabled, processor, auth type, secret reference, settings, created and modified by and when | 
Kept until deleted
 | 
Outgoing webhook | 
Name, target URL, event subscriptions and filters, transformer, auth, retry policy, timeout, blocked notification recipients, settings, created and modified by and when | 
Kept until deleted
 | 
Change history | 
Webhook, user, timestamp, action (create, update, enable, disable, rotate secret, delete), field-level before and after values with secrets removed | 
Long, configurable
 | 
Call log | 
Direction, webhook, event or delivery ID, attempt number, status, HTTP code, duration, redacted and truncated request and response, error | 
Short, configurable (for example 30 days), purged by a scheduled task
Change history rows are written by object event handlers on the webhook classes, so changes made through the API are captured too, not only changes made in the UI. Key actions (secret rotation, delete) also go to the Xperience event log. Webhook definitions start in the codebase and deploy through CI/CD. After the first deploy they belong to administrators in each environment, so later deployments must not overwrite environment changes. The project's CD repository.config controls this, not the extension: RestoreMode Create only adds new objects and never modifies existing ones (docs). Secret values and the call log are never included in CI/CD.
## Admin UI
Most pages use the built-in UI page templates (listing, edit, side navigation). Only the call log viewer, test console, and dashboard need custom React templates built with `@kentico/xperience-admin-components`.
 | 
Page | 
Template | 
Notes
 | 
Webhooks (Labs) application | 
Application | 
Under Development. Global, not workspace-scoped. Declares View, Create, Update, Delete plus custom ManageSecrets and Replay permissions.
 | 
Incoming webhooks list | 
Listing | 
Name, processor, enabled, last call, last status. Filter by status.
 | 
Outgoing webhooks list | 
Listing | 
Name, target host, events, transformer, enabled, failure count.
 | 
Webhook edit (both types) | 
Side navigation + Edit | 
Tabs: General, Filters (outgoing only: content type, channel or workspace), Authentication, Notifications (outgoing only), Settings (from the processor or transformer), Call log, Change history. Processor and transformer dropdowns list what developers registered.
 | 
Secret generate or rotate | 
Edit with show-once result | 
Behind ManageSecrets.
 | 
Call log | 
Listing, then custom detail | 
Filter by webhook, status, date. Detail shows redacted request and response. Replay and skip actions behind Replay permission; skipping a failed delivery unblocks a paused webhook.
 | 
Test console | 
Custom React | 
Send a ping or sample event to an outgoing target; show the expected signature and a sample `curl` for an incoming endpoint.
 | 
Dashboard | 
Custom React | 
Calls and failures over time per webhook, following the Simple Stats chart approach.
## SaaS considerations
The design uses the Xperience database, standard ASP.NET Core, built-in scheduled tasks, and Azure Storage Queues, all of which are available in SaaS.
- 
Multiple instances: SaaS can add an auto-scaling instance under load (source). Each instance has its own in-memory buffer, and all instances read the same Azure Storage Queue. The queue's visibility timeout keeps two instances from handling the same message at once.
- 
Scheduled task interval: the UI allows intervals down to 1 second, but 5 minutes is the practical interval. Sending runs in background services; the scheduled task only cleans up.
- 
Restarts and deployments: deliveries already in the durable queue resume after a restart. Deliveries still in the in-memory buffer are flushed on shutdown; a crash can lose the last 1 to 2 seconds of events, which is accepted for a Labs project.
- 
Secrets: stored in the database, so each environment keeps its own. The DPAPI key comes from a shared appsettings value, so a database restored into another environment can still decrypt them.
- 
Environment ownership: definitions arrive with the first deployment through CD with `RestoreMode` set to `Create`, then administrators own them. Webhooks restored into a new environment start disabled so QA never calls a production endpoint by accident.
- 
Outbound IPs: the App Service has an outbound IP range, but it is not published. Receivers cannot allowlist Xperience SaaS by IP, so signature verification is required, and the docs should say so.
- 
Queues: Azure Storage Queues are available in SaaS and are the default transport. The account comes from AccountInfo.CurrentAccount automatically. No separate message bus or connection setting is needed.
- 
CDN in front of the site: incoming endpoints must not be cached, and the IP allowlist must read the forwarded client IP correctly.
- 
Version target: match Simple Stats (Xperience 31.9.0 or newer, ASP.NET Core 10) unless an older floor is needed.
## Phased delivery
Each phase ships something usable on its own. Outgoing comes first because most of the expected volume comes from Xperience-side events.
- 
Foundation: data model, global admin application and permissions, list and edit pages, database-stored encrypted secrets, change history, Standard Webhooks signing library choice, and an end-to-end test harness run in CI: an example Xperience project, Azurite for the Azure Storage Queue transport (configured with the CMSAzure keys in appsettings.CI.json), a local test receiver that records requests and checks signatures, and browser tests for the admin pages (create, edit, show-once secret, permissions, change history).
- 
Outgoing: event sources (objects, content, forms, workflow), content type and channel or workspace filters, source-side filtering, ThreadQueueWorker buffer, Azure Storage Queue transport (database-table option), background sender with dead-letter queue, ordering keys, retries, call log, pass-through transformer, redaction helper.
- 
Incoming: endpoint, Standard Webhooks and API key auth, rate and size limits, idempotency, queued processing on the same transport, processor registration, inline and queued modes.
- 
Operations: test console, replay, 5-minute cleanup task, retention purge, dashboard, secret rotation with two active secrets, disabled-on-restore behavior, "Webhook blocked" notification email.
- 
Later options: workflow step and published-state filters, batching, custom automation step "Send webhook", a sample Azure Service Bus transport, sample processors and transformers (Slack, Teams, a CRM), and documented patterns for bulk inbound sources.
Each later phase adds end-to-end tests to the same harness, run against both transports (Azurite and the database table): delivery, signatures, retries, batching, and strict order (phase 2); signed, unsigned, duplicate, and rate-limited incoming requests (phase 3); replay, skip, and Blocked webhooks (phase 4). Multi-instance behavior cannot be tested locally (source), so web farm signals and queue claims also need a run in a deployed QA environment.
## Decisions and remaining questions
The first round of open questions is answered below. The sections above already reflect these decisions.
 | 
Question | 
Decision
 | 
Labs or fully supported? | 
Labs project. Does not replace the Zapier extension.
 | 
Where are secrets stored? | 
In the database. Incoming API keys are hashed, like GraphQL bearer tokens. Signing secrets and outgoing credentials use DPAPI with a shared appsettings key, like CMSHashStringSalt.
 | 
Fixed outbound IPs in SaaS? | 
A range exists for the App Service but is not published. Receivers must rely on signatures.
 | 
Scheduled task interval | 
1 second is the UI minimum; 5 minutes is the practical interval. Sending runs in background services instead.
 | 
Queuing | 
ThreadQueueWorker as the in-memory buffer; Azure Storage Queues as the durable queue.
 | 
Lost events on a crash | 
Accepted. This is a Lab, not an enterprise webhook service.
 | 
Storage account in SaaS | 
Provided automatically through AccountInfo.CurrentAccount (Kentico.Xperience.AzureStorage). Each environment has its own account, so queues never cross environments. SaaS populates the CMSAzure appsettings keys for each environment; locally and in CI the same keys point at Azurite. Xperience does not use Storage Queues itself, so the extension creates and names its own. Transport is chosen by one setting, Auto by default.
 | 
Ordering | 
Strict per webhook by default, so linked items arrive in the order they changed. Per source object is an option for throughput. When a delivery fails its last retry, the webhook stays paused (Blocked) until an administrator replays or skips it.
 | 
CI/CD for definitions | 
Yes for definitions. They move from codebase-owned to administrator and environment owned. The project's CD repository.config RestoreMode controls overwrite behavior.
 | 
Expected volume | 
High on the Xperience side (cascade publishing, event log, contacts, recipient lists). Default sizing: 10 events per second. Inbound queuing can be developer managed, with clear patterns and API support.
 | 
Signing format | 
Standard Webhooks.
 | 
Permissions scope | 
Global app. Outgoing filters start with content type and channel or workspace; workflow state and publish conditions later.
### Remaining questions
None. All questions raised so far are answered in the table above.
