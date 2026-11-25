# Slice 6 – Operations

Everything an administrator needs to run webhooks day to day, plus the full e2e run and docs. Read `PLAN.md`, `source-plan.md` ("Admin UI", "Auditing", "SaaS considerations", "Blocked notifications", "Phased delivery" → Operations), and the summaries in specs 1–5 first.

## Design references

Consult `..\xperience-by-kentico-admin-design-components` for admin UI design tokens and component examples (`AGENTS.md`, `registry.json`, `previews/*.png`, `src/components/**` stories, `src/styles/tokens.css`). Use `@kentico/xperience-admin-components` packaged components and tokens; copy a component only if the package lacks it. Charts: follow `..\xperience-by-kentico-simple-stats` (its client templates and chart approach).

## Ownership

- `src/Kentico.Xperience.Labs.Webhooks.Admin/**` (UIPages, Client, operations services), unit tests, `tests/e2e/**`, `docs/**`, `README.md`, DancingGoat sample changes (record in overlay).

## Contents

1. **Call log** (app-level page and per-webhook tab): listing filterable by webhook, direction, status, date; custom detail (React) with redacted request/response, headers, timing, attempt, error. **Replay** and **Skip** actions behind `Webhooks.Replay` (use slice 4 services); skipping/replaying the blocking delivery unblocks the webhook. Incoming dead-lettered messages: replay (re-enqueue) too, if slice 5 kept the payload.
2. **Test console** (custom React): pick an outgoing webhook, send a ping (`webhook.ping` event) or a sample event of a selected type through the real pipeline (or direct send, decide; show the result inline); for incoming webhooks, show the endpoint URL, expected signature for a sample body with a chosen timestamp, and a ready `curl` command (secret placeholder, never the stored secret). "Flush now" button (web farm signal) for the buffer.
3. **Dashboard** (custom React, app landing page): calls and failures over time per webhook (last 24 h / 7 d), Blocked webhooks with link, pending deliveries per transport, active transport name (and whether Auto fell back to Database), dead-letter counts.
4. **Scheduled task** (every 5 minutes, registered/created by the installer as a scheduled task object): requeue stalled deliveries (claimed past `ClaimedUntil`, or Pending with no queue message), purge call log older than `CallLogRetentionDays` and change history older than `ChangeHistoryRetentionDays`, purge finished `QueueMessage` rows.
5. **Secret rotation** UX: two active secrets during the window, clear display of "previous secret expires at", early revoke action.
6. **D10 disabled-on-restore**: webhooks whose `EnabledEnvironment` differs show "Disabled in this environment" with an enable action; nothing sends or accepts until re-enabled; secrets that fail to decrypt show "Regenerate secret".
7. **Blocked notification**: install a "Webhook blocked" notification (`KenticoLabsWebhooks_WebhookBlocked`) in the Notifications application if missing (`NotificationEmailInfo`), placeholders (webhook name, failed delivery ID, last error, attempt count, call log link) via `NotificationEmailPlaceholderConfigurationStore`; on Blocked send one message per selected user with `INotificationEmailMessageProvider.CreateEmailMessage` + `IEmailService`. Verify with Mailpit (http://localhost:8025, API `/api/v1/messages`).
8. **Listing polish** (orchestrator review of slice 3 screenshots): the outgoing list at 1440 px truncates nearly every column ("Act…", "Enabl…", "Transfor…", names). Reduce or merge columns (e.g. status tag covers enabled/blocked/disabled-here; events as a count or short list; drop failure count when 0 via status), set sensible min widths, and check the incoming list the same way. Re-shoot `admin-outgoing-list.png`.
9. **Docs**: `docs/Usage-Guide.md` – install, registration, options table, transports (Auto/Azure/Database/Custom and switching), writing processors/transformers with settings, custom events, security notes (signatures required in SaaS, no IP allowlisting of SaaS), CD `RestoreMode` Create guidance, CDN/forwarded headers, high-volume inbound patterns, limits (Labs, crash loses buffer). `README.md` feature overview + screenshots. `docs/Contributing-Setup.md`: running the harness and both-transport e2e.

## Tests

- Unit: purge/requeue queries where testable, signature preview, notification placeholder resolution.
- E2E: replay and skip unblock a Blocked webhook; call log detail shows redacted headers (no `Authorization` value, no secret); test console ping reaches the receiver; dashboard renders counts; rotation – old and new secret both verify at the receiver during the window (receiver endpoint configured with either secret); notification email arrives in Mailpit for a Blocked webhook; disabled-on-restore simulated by changing `KenticoLabsWebhooks:EnvironmentName` (env var through AppHost) and checking the webhook no longer sends.
- Full regression: all Playwright projects (admin, receiver, outgoing, incoming, operations) on both transports. Screenshots (`npm run screenshots`) for dashboard, call log detail, test console; inspect them.

## Done when

- Build, unit tests, format, client and e2e lint/format/typecheck pass; full e2e on both transports passes (exact commands and results).
- Append `## Operations summary`. Do not commit.

## Operations summary

Done 2026-11-24. New code in `src/Kentico.Xperience.Labs.Webhooks.Admin/Operations/` (services), `UIPages/Dashboard`, `UIPages/CallLog`, `UIPages/TestConsole`, and `Client/src/{dashboard,call-log,test-console,shared}`.

### Pages (`/admin/webhooks/...`)

| Route | Class | Template |
| --- | --- | --- |
| `dashboard` (nav 100, landing page) | `Dashboard.WebhooksDashboardPage` | `@kentico/xperience-labs-webhooks-admin/Dashboard` (React; amCharts 5 stacked columns as in Simple Stats) |
| `call-log` (nav 400) | `CallLog.CallLogListingPage` | Listing: when, webhook (name lookup; "Deleted webhook (id)"), direction, status, HTTP, attempt, error; message ID hidden but searchable. Filters: direction, status, webhook (`Outgoing:5` keys), period (1 h / 24 h / 7 d) |
| `call-log/{id}`; `outgoing/{id}/call-log/{callId}`; `incoming/{id}/call-log/{callId}` | `CallLogDetailPage`, `OutgoingWebhookCallLogDetailPage`, `IncomingWebhookCallLogDetailPage` (shared base; tab variants show only calls of their webhook) | `.../CallLogDetail` (React): summary, redacted headers, pretty-printed bodies, Replay delivery / Skip delivery (outgoing), Replay call (dead-lettered queued incoming), callout when the delivery blocks its webhook |
| `test-console` (nav 500) | `TestConsole.WebhookTestConsolePage` | `.../TestConsole` (React) |

Per-webhook Call log tab rows open the detail page under the tab. Commands: dashboard `LOAD` (View), `REPLAY_DEAD_LETTERS` (Replay); detail `REPLAY`, `SKIP` (Replay); test console `SEND`, `FLUSH` (Update), `PREVIEW` (View; stored secret needs Manage secrets); listings `EnableHere` (Update).

### Decisions

- **Test console sends directly** (`WebhookTestConsoleService.SendAsync` → `IWebhookRequestSender`): same transformer, signing (current + previous), URL validation and address pinning, credentials; no delivery row, so order, sequence numbers, failure count, and Blocked state are untouched and it works for blocked or disabled webhooks. Writes a call log row with details (error text "Sent from the test console."). Event types: `webhook.ping` plus the built-ins with sample data (`WebhookSampleEvents`).
- **Incoming signature preview** never shows the stored secret: the user types the secret (sent once in the command, not stored or logged) or, with Manage secrets, signs with the stored secret (only the signature leaves the server). Otherwise the curl command has `<signature>` / `<api-key>` placeholders. Pure builder `WebhookSignaturePreviewBuilder`.
- **Dead letters**: new internal `IWebhookQueueInspector` on the Azure and database queues (counts; receive and delete dead letters). Incoming dead-letter replay (`WebhookDeadLetterService`) re-enqueues the original `IncomingQueueMessage` (fresh dequeue count) and deletes the dead letter: one call (webhook GUID + message ID) from the call detail, or all from the dashboard. Outgoing dead letters are not replayed (deliveries are, through `IWebhookDeliveryService`); the maintenance task deletes them once the delivery is no longer Failed. Custom transport: no counts, no dead-letter replay.
- **Scheduled task and notification**: `WebhooksOperationsInstaller` (separate from the module installer; a failure is only logged, `INSTALL_OPERATIONS_FAILED`) creates the `KenticoLabsWebhooks_Maintenance` scheduled task configuration (every 5 minutes) and the `KenticoLabsWebhooks_WebhookBlocked` notification (template `Kentico.General`, sender `no-reply`, event type Custom) **only when missing**; administrators own both afterwards. Fixed GUIDs `…0b01` / `…0b02`. Both are CI-serialized: `CIRepository/@global/cms.notificationemail/kenticolabswebhooks_webhookblocked.xml` and `cms.scheduledtaskconfiguration/kenticolabswebhooks_maintenance.xml` (keep them). `ScheduledTaskConfigurationData` must be "" (NOT NULL column); `ScheduledTaskConfigurationIsSystem` is not in the 31.10.3 API the library compiles against.
- **Maintenance** (`WebhookMaintenanceService`, task `WebhookMaintenanceScheduledTask`, identifier `Kentico.Xperience.Labs.Webhooks.Maintenance`): requeues only the head delivery per active webhook enabled here (per ordering key for per-object webhooks) when Sending with an expired claim, or Pending and due for more than 5 minutes; deletes call log and change history by their retention; finished deliveries (and Failed ones that no longer block) older than `CallLogRetentionDays`; database outbox rows of finished or missing deliveries; outgoing dead letters whose delivery is no longer Failed, or older than retention; incoming dead letters (and blobs) and leftover blobs older than retention. Bounded per run (5000-row delete batches, 20×32 dead letters, 2000 blobs). The summary is the task's last result (seen: "… dead letters 2 …" after the blocked e2e deliveries were replayed); failing steps log `MAINTENANCE_STEP_FAILED`.
- **Blocked notification**: `IWebhookBlockedNotifier`, called by `WebhookDeliveryProcessor` right after `WEBHOOK_BLOCKED`; one `CreateEmailMessage` + `IEmailService.SendEmail` per enabled user with an email from `OutgoingWebhookNotifyUserGuids`; never throws. Placeholders `WebhookName`, `WebhookCodeName`, `FailedDeliveryId`, `MessageId`, `LastError`, `AttemptCount`, `CallLogUrl`, `WebhookUrl` (registered with `NotificationEmailPlaceholderConfigurationStore` in module init). Links: new option **`AdministrationUrl`**, else the last administration request the instance served (`WebhookAdminLinks.Remember`, called by the dashboard, call log, and test console pages), else a relative path.
- **Rotation UX**: the secret component shows "Rotation in progress … previous … expires at …" and **Revoke previous now** (new form component command `RevokePrevious` → `WebhookSecretManager.RevokePrevious`; Manage secrets; change history Secret changed).
- **D10 UI**: listings' status column shows *Disabled here* (tooltip names the environment) with the row action **Enable in this environment** (`EnableHere`, Update); General tab callout "Disabled in this environment". Secrets this environment can't decrypt: General tab callout "Regenerate the signing secret", Authentication tab warning and a **Regenerate …** button. Regenerating drops an undecryptable current secret instead of keeping it as previous, and the sender skips an undecryptable *previous* secret (the D10 e2e found deliveries failing after a regeneration).
- **Listing polish**: outgoing columns Name, Target host, Events (first name, then "+N more"), Status (Active / Blocked / Disabled / Disabled here; failure count in the Active tooltip), Last delivery; Transformer, Enabled, and Failures columns removed. Incoming: the Enabled column became a Status component column. Wider date and status columns in the call log tabs. `admin-outgoing-list.png` re-shot.
- **AppHost**: optional `Webhooks:EnvironmentName` and `Webhooks:SecretEncryptionKey` → `KenticoLabsWebhooks__EnvironmentName` / `__SecretEncryptionKey` (D10 e2e). No DancingGoat change (overlay unchanged).
- **Client**: `@amcharts/amcharts5` 5.21.2 as a direct dependency (already in the tree through `@kentico/xperience-admin-components`; webpack size warning). Colors only from admin `Colors` tokens (chart fallbacks as in Simple Stats). No CSS loader added: inline styles with token variables.

### D15 refinement (user decision)

- `.github/workflows/ci.yml` e2e job: new step after "Create database" in `examples/DancingGoat`: `dotnet run --project . --configuration Release --no-build --no-launch-profile -- --kxp-ci-disable --format json` (job env `ASPNETCORE_ENVIRONMENT=CI`); throws when the JSON `success` is false. `.azuredevops` runs no e2e.
- `tests/e2e/playwright.config.ts`: `workers: isCi ? 3 : 1`, with the reason in the comment. No test depends on CI repository files.
- Docs: Usage Guide "Known issues", `tests/e2e/README.md`, `docs/Contributing-Setup.md`.

### Tests

- Unit: `tests/Kentico.Xperience.Labs.Webhooks.Tests/Operations/OperationsTests.cs` (43): maintenance SQL (heads only, per-key partition, blocking delivery kept, queue-row purge), result summary, scheduler interval format, notification content uses every placeholder, placeholder values and links (configured URL, remembered request, unknown), signature preview (verifies with `StandardWebhooks.Verify`, no secret in the output, placeholders, API key header, shell quoting), sample events serialize, dashboard buckets (24 h / 7 d, status groups, rows outside the range, key parsing), listing statuses, call detail mapping (headers, pretty JSON, delivery actions, dead-lettered incoming), period filter, dead-letter matching. Total **341** passed.
- E2E project `operations` (`tests/e2e/operations/`, 6 tests): replay of the blocking delivery (Bearer `Authorization` and `webhook-signature` shown `[redacted]`, token and secret absent from the detail page; events 1 and 2 delivered in order; listing Active), skip (only the held event arrives), Blocked notification email in Mailpit (subject has the webhook name, body links `/admin/webhooks/call-log/{id}`), test console ping (valid signature at the receiver; dashboard lists the webhook and the transport), test console incoming preview (its signature and curl headers are accepted by the endpoint, 202; curl has no secret), rotation (both secrets verify, two signatures; revoke → old secret invalid, one signature).
- E2E project `environment` (`tests/e2e/environment/restore.spec.ts`, D10): two phases gated by `E2E_RESTORE_PHASE` (unset: no tests, so `npm test` and CI skip it).
- Existing tests updated: navigation lands on `/dashboard`; outgoing listing no longer shows "Yes"; rotation text "expires at"; screenshots assert "+1 more".

### Results

- `dotnet restore Kentico.Xperience.Labs.Webhooks.slnx --locked-mode` OK; `dotnet build Kentico.Xperience.Labs.Webhooks.slnx --no-restore` 0 errors (only the existing Pkcs NU1902/NU1903 warnings); `dotnet test tests/Kentico.Xperience.Labs.Webhooks.Tests` 341 passed; `dotnet format … --verify-no-changes` clean. Client (`src/…/Client`) and `tests/e2e`: `npm run format:check`, `npm run lint`, `npm run typecheck` clean; client `npm run build` OK (bundle size warning from amCharts).
- E2E, one project at a time, `npx playwright test --project=<p>` in `tests/e2e` (counts include `admin-setup`):

  | Project | AzureStorageQueue (`aspire run`) | Database (`$env:Webhooks__Transport='Database'; aspire run`) |
  | --- | --- | --- |
  | admin-tests | 9 passed (after updating the rotation text assertion) | 9 passed |
  | receiver | 4 passed | 4 passed |
  | outgoing | 9 passed | 9 passed |
  | incoming | 11 passed | 11 passed |
  | operations | 7 passed (twice) | 7 passed |
  | environment (D10) | prepare 2 passed (`$env:E2E_RESTORE_PHASE='prepare'`), then restart with `Webhooks__EnvironmentName=QA`, `Webhooks__SecretEncryptionKey=e2e-restore-test-key-0123456789abcdef`, verify 2 passed (`E2E_RESTORE_PHASE=verify`) | not run |

  After the last UI tweaks (events cell "first +N more", column widths, no test console toasts) admin-tests 9 and operations 7 passed again on AzureStorageQueue; the Database runs were before those tweaks.
- Parallel pass with Xperience continuous integration off (Database transport): DancingGoat stopped, `dotnet run --project . --no-build -- --kxp-ci-disable --format json` in `examples/DancingGoat` → `{"success":true,"changed":true,…}`; `npx playwright test --project=admin-tests --project=receiver --project=outgoing --project=incoming --project=operations --workers=3` → **37 passed (2.4 min)**, no hang. Restored: `--kxp-ci-enable` → success, `--kxp-ci-status` → `{"success":true,"enabled":true,…}`.
- Screenshots (`npm run screenshots`, AzureStorageQueue) inspected: `images/screenshots/admin-dashboard.png`, `admin-call-detail.png`, `admin-test-console.png`, `admin-outgoing-list.png` (re-shot, no truncated columns at 1440 px), new `admin-incoming-list.png`; the others regenerated unchanged in content.
- CI repository after all runs: no test data; new files to keep: `@global/cms.notificationemail/kenticolabswebhooks_webhookblocked.xml`, `@global/cms.scheduledtaskconfiguration/kenticolabswebhooks_maintenance.xml`.

### Known limits

- Incoming dead-letter replay (call detail and dashboard) is unit-tested only for matching; no e2e (DancingGoat has no processor that fails until it dead-letters). Azure dead-letter scans are bounded (20×32 messages per call), so a specific dead letter behind many others may need another try.
- Dashboard Azure queue counts are approximate; the custom transport shows no counts.
- `AdministrationUrl` unset and no admin request since start: notification links are relative paths.
- Test console sends bypass the queue; they don't test the queue or ordering path (the e2e delivery tests do).
- The D10 e2e needs two AppHost restarts and is not part of `npm test` or CI; it ran on AzureStorageQueue only.
- The maintenance task requeues stalled deliveries after 5 minutes; a delivery whose message was lost waits up to ~10 minutes.
- Multi-instance behavior (web farm flush signal, requeue running on several instances) untested locally.
