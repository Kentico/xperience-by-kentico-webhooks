# Slice 5 – Incoming pipeline

External services call Xperience; registered processors handle the payload. Read `PLAN.md`, `source-plan.md` ("Incoming webhooks", "Security"), and the summaries in specs 1–4 first.

## Ownership

- `src/Kentico.Xperience.Labs.Webhooks.Admin/Incoming/**`, endpoint registration, DI; reuse slice 4's transport inbox and call log helper.
- Unit tests, `tests/e2e/incoming/**` (new Playwright project), `tests/e2e/shared/**` helpers.
- `examples/DancingGoat/**` for endpoint mapping (if the library needs an explicit `app.Map...` call) and the sample processor (D12); record in `dancinggoat-overlay.md`.

## Contents

1. **Endpoint** `POST /webhooks/in/{webhookGuid}`: minimal API mapped by the library (prefer automatic mapping through Xperience's startup hooks or a documented `app.UseKenticoLabsWebhooks()`; pick one and document it). No admin cookie auth, no antiforgery, `Cache-Control: no-store`. Works behind a CDN: client IP from forwarded headers only when ASP.NET Core forwarded headers middleware is configured (document it).
2. **Checks in order**: webhook exists and enabled in this environment (404 otherwise, no detail), payload size (`MaxPayloadBytes` per webhook or default; 413), rate limit per webhook (ASP.NET Core rate limiter partitioned by webhook GUID; 429 with `Retry-After`), authentication (Standard Webhooks signature with timestamp window and all active secrets incl. rotation, or API key header hash compare; 401), optional IP allowlist (403). Every request, including rejected ones, writes a call log row (redacted).
3. **Idempotency**: `webhook-id` (or API-key mode: configurable sender delivery ID header, e.g. `X-Request-Id`) – duplicate of an already accepted message → 200 with call log status Duplicate; processor not run again.
4. **Hand-off**: Inline → run the processor, map `IncomingWebhookResult` to the response. Queued (default) → store body inline in the message or in the blob container when larger than `LargeBodyThresholdBytes` (Database transport: in the table row), enqueue to `{prefix}-incoming`, return 202 with `{ "messageId": ... }`; a background worker runs the processor, retries `RetryLater` with backoff, dead letters after max attempts, writes call log rows for processing results.
5. **Processor execution**: resolve by code name from the registry, pass typed settings (D9 JSON), timeout, exceptions → failure with error in call log (no stack trace in HTTP response).
6. **Update webhook stats**: `LastCallWhen`, `LastCallStatus`.
7. **Developer-managed inbox**: document how to route the endpoint into a custom `IWebhookInbox` for bulk sources (docs section; code only as far as the custom transport registration already allows).
8. **Sample processor** in DancingGoat (D12) `dancinggoat.contact-upsert`: payload `{ email, firstName, lastName }` → create or update a contact (`ContactInfo`), settings model with a default contact status or similar small field.

## Tests

- Unit: check order, auth (signature valid/invalid/expired, rotated secret, API key), size and rate limit decisions, idempotency, result mapping.
- E2E via WebhookReceiver `POST /send` against the DancingGoat endpoint: signed request → 202 (queued) then the contact exists (check through admin UI or management MCP/REST is fine – prefer admin UI); inline mode → 200 with processor result; unsigned / wrong signature → 401; expired timestamp → 401; duplicate `webhook-id` → processed once; API key mode valid/invalid; oversized → 413; burst over rate limit → some 429; disabled webhook → 404. Run on both transports.

## Done when

- Build, unit tests, format, lint pass; incoming e2e passes on both transports (exact commands and results).
- Append `## Incoming summary` (endpoint mapping, options, known limits).
- Do not commit.

## Incoming summary

Done 2026-11-24. Code in `src/Kentico.Xperience.Labs.Webhooks.Admin/Incoming/Pipeline/` plus `KenticoLabsWebhooksEndpointRouteBuilderExtensions.cs`; DI in `AddIncoming` (`KenticoLabsWebhooksServiceCollectionExtensions.cs`).

### Endpoint mapping (decision)

Explicit `app.MapKenticoLabsWebhooks()` (public, root namespace, returns `IEndpointConventionBuilder`), not automatic mapping: an `IStartupFilter` would run before the application's forwarded headers middleware and outside Xperience's pipeline. Minimal API `MapPost(IncomingWebhookEndpoint.ROUTE_TEMPLATE)`, `.AllowAnonymous().DisableAntiforgery().ExcludeFromDescription()`. Every response: `Cache-Control: no-store`; `IStatusCodePagesFeature` disabled (DancingGoat's `UseStatusCodePagesWithReExecute` would turn a bodiless 404 into HTML). Body read in 16 KB chunks up to the limit; `IHttpMaxRequestBodySizeFeature` raised to limit + 1 so per-webhook limits above Kestrel's 30 MB work. Client IP = `Connection.RemoteIpAddress` (forwarded headers middleware documented). Not mapped → the worker writes event log warning `INCOMING_ENDPOINT_NOT_MAPPED` at startup (`IncomingWebhookEndpointState`). DancingGoat `Program.cs` calls it before `app.Kentico().MapRoutes()` (overlay updated).

### Check order and status codes (`IncomingWebhookRequestHandler`)

1. Unknown GUID → 404 no body, **no call log row** (nothing to attach it to). Webhook not enabled, or enabled in another environment (D10) → 404 no body, row Rejected.
2. `Content-Length` > limit (webhook `MaxPayloadBytes` or `Incoming:MaxPayloadBytes`) → 413.
3. Rate limit (`PartitionedRateLimiter`, fixed 1-minute window, partition = webhook GUID + limit, per instance) → 429 + `Retry-After`; summary row RateLimited. The body is not read before this.
4. Body read; longer than the limit (chunked requests) → 413.
5. Authentication → 401 `{"error":"Authentication failed."}`; the detailed reason (missing headers, bad signature, timestamp too old/new, no secret, undecryptable secret, missing/wrong API key) only in the call log.
6. IP allowlist → 403 (an invalid stored list refuses every address; empty allows all).
7. Duplicate: same message ID in flight on this instance → 409 (row Duplicate); already accepted (Succeeded call log row for webhook + message ID, index `(Direction, WebhookID, MessageID)`) → 200 `{"messageId","duplicate":true}`, summary row Duplicate, processor not run.
8. Processor code name not registered → 503 (sender retries after a deploy), row Failed.
9. Inline → processor result; Queued → 202 `{"messageId"}`; enqueue failure → 503.

Unexpected exception → 500 `{"error":"Processing failed."}`, row Failed, event log. Every call of an existing webhook writes a call log row (API key header redacted whatever its name, on top of `RedactedHeaders`) and updates `LastCallWhen`/`LastCallStatus` with direct SQL (`IncomingWebhookStore`, no Info Set). Rejected rows keep the sender's message ID when it sent one.

### Auth modes

- Standard Webhooks: `StandardWebhooks.Verify` with the current secret + the previous one while `…PreviousExpiresWhen` is in the future; tolerance `Incoming:TimestampTolerance` (5 min).
- API key: header `ApiKeyHeaderName` (default `X-Api-Key`), `ApiKeyHasher.VerifyAny` over current + unexpired previous hash.
- Webhook definitions (decrypted secrets, parsed allowlist) cached in memory by GUID (`IncomingWebhookCache`, `IProgressiveCache`, dependency `kenticolabswebhooks.incomingwebhook|all`). Runtime-state SQL does not touch the dependency.

### Idempotency

Message ID = `webhook-id`; API key webhooks without it use the first header present from new option `Incoming:DeliveryIdHeaders` (default `X-Request-Id`, `Idempotency-Key`). **Decision:** a global option, not a per-webhook column (would need a column, codegen, and UI; can be added later). No ID → a new `msg_` ID, no dedupe. IDs > 100 chars → `sha256:<hex>`. "Accepted" = a Succeeded call log row (queued 202 or successful inline/worker run), so a resend after a 401/503/Rejected is processed again.

### Inline / queued, large bodies

- Processor runner: own DI scope, `registry.CreateIncomingProcessor`, timeout `Incoming:ProcessorTimeout` (30 s; `WaitAsync`, so a processor ignoring the token still times out), exception → failure `Type: message` (call log + event log `PROCESSOR_FAILED`, never in the HTTP response).
- Inline mapping: Success → its status/body; Rejected → its 4xx + `{"error": reason}`; RetryLater → 503 (+ `Retry-After` from its delay); exception → 500; timeout → 503.
- Queued: `IncomingQueueMessage` JSON (`version, webhookId, webhookGuid, messageId, timestamp, receivedWhen, contentType, headers, body` base64 | `blobName`, `bodyLength`) to `IWebhookInbox` (`{prefix}-incoming`). Headers kept except `Authorization`, `Proxy-Authorization`, `Cookie`, and the API key header. Blob (`{guid}/{yyyyMMdd}/{n}` in `GetIncomingBlobContainer()`) when the container exists (Azure transport only) and the body > `LargeBodyThresholdBytes` or the inline message > 60 KB (Azure's 64 KB limit; base64 makes a 48 KB body ~64 KB). Database transport: always in the queue row. Custom transport: always inline.
- Worker `IncomingWebhookWorker` (same loop as the outgoing sender, `WebhooksRuntimeState.WaitUntilReadyAsync`), `IncomingWebhookQueueProcessor` per message. Invalid message → dead letter. Webhook deleted/disabled meanwhile → row Failed "dropped", blob deleted, complete (**decision**: dropped, like outgoing). Missing blob → dead letter. Attempt = dequeue count. Success/Rejected → row, blob deleted, complete. RetryLater/failure/timeout → row Failed, abandon with the processor's delay or backoff (`WebhookBackoff`, `Incoming:BackoffBase` 10 s, `BackoffMax` 10 min, ≤ 7 days); attempt ≥ `Incoming:MaxAttempts` (5) → dead letter (`WebhookDeadLetter`), blob kept for a replay. Worker rows: method `QUEUE`, duration = time since received. Unexpected handling errors → abandon, dead letter after 10 receives.
- New options (`WebhookIncomingOptions`, validated): `TimestampTolerance`, `DeliveryIdHeaders`, `ProcessorTimeout`, `WorkerEnabled`, `MaxConcurrentProcessing` (4), `MaxAttempts`, `BackoffBase`, `BackoffMax`, `PollInterval` (1 s), `VisibilityTimeout` (2 min, must exceed `ProcessorTimeout`).

### Sample processor (D12)

`examples/DancingGoat/Webhooks/ContactUpsertProcessor.cs`, `dancinggoat.contact-upsert` ("Create or update contact (sample)"): body `{email, firstName, lastName}`; invalid JSON → Rejected 400, no valid email → 422; matches by `ContactEmail`; settings `UpdateExisting` (checkbox, default on) and `Notes` (set on new contacts); returns `{"contactGuid", "created"}`. Registered in `AddDancingGoatWebhooks()`.

### Docs

`docs/Usage-Guide.md` "Incoming webhooks": mapping, check table, auth, forwarded headers, duplicates, queued/inline, processor example, developer-managed inbox (Custom transport with an own `IWebhookInbox`, or `WorkerEnabled = false` and read the queue yourself), known limits. `tests/e2e/README.md`: `incoming` project, both-transport commands, run webhook projects one at a time.

### Flaky admin test (task 0)

The trace showed the URL was right (role N/permissions); the real failure: the permission drop-down was clicked before the application choice reached the page, so it never opened and option "Update" never appeared (the Roles listing in the snapshot was the afterEach cleanup). `restrictedUser.ts`: waits for the role edit URL (`waitForURL`) and builds the permissions URL from the role ID; new `openUntilVisible(dropDown, option)` clicks the application and permission drop-downs until the option shows (`toPass`). Also `webhooksAdminPage.deleteIfExists/deleteFromListing` now search the listing by name first (`shared/adminListing.ts`: `searchListing` waits for the `/admin/api/cmd` loads, `listingEmptyState` covers "We couldn't find any matches"): with many parallel webhooks the row could be on page 2 and was left behind (happened once).

### Tests and results

- Unit: `tests/Kentico.Xperience.Labs.Webhooks.Tests/Incoming/IncomingPipelineTests.cs` (41 tests): signature valid / changed body / wrong secret / missing headers / old / future / in window, rotation (previous until expiry), no or undecryptable secret, API key current / previous / expired / wrong / missing / custom header; IP allowlist; message ID resolution and hashing; inline result mapping (no exception text in the body); timestamp fallback; rate limiter per webhook; queue decisions (complete, backoff, dead letter, 7-day clamp); blob decision; queued header filtering; queue message round trip; options validation; handler order with fakes (unknown 404 without log, disabled 404 logged, Content-Length 413 before rate limit, 429 before body read/auth with `Retry-After` and summary row, 413 on read, 401 before IP, 403, 202 enqueue, enqueue failure 503, inline result, duplicate 200, in-flight 409 and release, unregistered processor 503, API key header redacted).
- `dotnet restore Kentico.Xperience.Labs.Webhooks.slnx --locked-mode` OK; `dotnet build Kentico.Xperience.Labs.Webhooks.slnx --no-restore` 0 errors (2 existing Pkcs NU warnings); `dotnet test tests/Kentico.Xperience.Labs.Webhooks.Tests` 298 passed; `dotnet format Kentico.Xperience.Labs.Webhooks.slnx --no-restore --verify-no-changes` clean. `tests/e2e`: `npm run format`, `npm run lint`, `npm run typecheck`, `npm run format:check` clean.
- E2E project `incoming` (`tests/e2e/incoming/incoming.spec.ts`, `incomingWebhookSetup.ts`; 10 tests): queued 202 + contact in the Contacts app; inline 200 created true/false + 422; unsigned / wrong secret / bad signature / expired → 401 and 4 Rejected call log rows; inline duplicate `webhook-id` processed once; queued duplicate not processed again (2 Succeeded + 1 Duplicate rows); API key valid, `X-Request-Id` duplicate, invalid, missing; 413; 80 KB queued body (blob on Azure, row on Database); burst of 12 at limit 5 → exactly 5×202 and 7×429, then 429 with `Retry-After`; disabled → 404 empty body. Webhooks and contacts deleted after each test.
- `npx playwright test --project=<p>`, one project at a time. AzureStorageQueue (`aspire run`): incoming 11 passed (10 + admin-setup), outgoing 9, admin-tests 9, receiver 4. Database (`$env:Webhooks__Transport = 'Database'; aspire run`): incoming 11, outgoing 9, admin-tests 9, receiver 4. Admin-tests alone 3 runs in a row 9/9 after the fix. No test webhooks, roles, users, contacts, queue rows, or CIRepository files left.

### Known limits

- Rate limit and in-flight duplicate check are per instance (web farm: separate budgets; two instances can accept the same message ID at the same moment).
- Duplicate detection depends on call log retention.
- Unknown-GUID calls are not logged; 429 rows are still written (summary only), one per request.
- One combined parallel run of incoming + outgoing + admin projects (~10 workers) hung DancingGoat: Xperience CI repository writes (`CI_FileMetadata` bulk insert with TABLOCK) waited on an open transaction of a parallel user/role deletion, and the site stopped answering until restarted (16 failures, leftovers cleaned through the UI, one orphan CI file of a deleted test webhook removed). Not in the webhook pipeline; each project alone passes. CI runs 1 worker.
- A custom inbox gets bodies inline (no blob).

### For slice 6

- Call log UI: incoming rows have `CallLogRequestMethod` `POST` (endpoint) or `QUEUE` (worker runs; `CallLogAttemptNumber` = dequeue count). Statuses used: Succeeded, Rejected, Failed, Duplicate, RateLimited.
- Incoming dead-letter replay: `{prefix}-incoming-dead-letter` holds `WebhookDeadLetter` with the original `IncomingQueueMessage` JSON as `Body`; re-enqueue `Body` to `IWebhookInbox`. Blobs stay until then; the purge task should delete blobs older than retention.
- Test console: post through the receiver or call `IncomingWebhookRequestHandler.HandleAsync` directly.
- Dashboard: inbox counts (`QueueMessage` rows with queue `{prefix}-incoming`, Azure `GetProperties`), `Incoming:WorkerEnabled`, `IncomingWebhookEndpointState.IsMapped`.
