# Slice 2 – Test harness (external system simulator + Aspire)

Runs in a git worktree in parallel with slice 1, which is rewriting `src/**` in the main checkout. Read `PLAN.md` (D2, D6, D7, D11) and `source-plan.md` ("Phased delivery", "Developer extensibility" transports) first.

## Ownership

- New `examples/WebhookReceiver/**` (project + README).
- `examples/AppHost/**`, root `Directory.Packages.props` (Aspire group only), root `Kentico.Xperience.Labs.Webhooks.slnx` (add the receiver project only), `.gitignore`.
- `tests/e2e/shared/**` (new receiver client + config), `tests/e2e/README.md`, a smoke spec for the receiver under `tests/e2e/receiver/` with its own Playwright project.
- `examples/DancingGoat/**` only if needed for Azurite keys (prefer passing env vars from the AppHost). Record any DancingGoat change in `.claude/skills/update-xperience/references/dancinggoat-overlay.md`.
- Do not touch `src/**` or `tests/Kentico.Xperience.Labs.Webhooks.Tests/**`.

## WebhookReceiver (minimal API, .NET from `global.json`, no Xperience dependency)

Simulates the external services on both sides. File storage only: one JSON file per recorded request under a data directory (config `Receiver:DataPath`, default `App_Data/receiver` in the project, gitignored). Thread-safe writes; IDs are sortable (timestamp + counter) so tests can read in arrival order.

Endpoints:

- `GET /health`.
- `PUT /endpoints/{name}` body `{ secret?: "whsec_...", failNext?: n, failStatus?: 500, delayMs?: 0, responseStatus?: 200, responseBody?: "..." }` – configure a named endpoint (stored in a JSON file). `GET`/`DELETE /endpoints/{name}`.
- `POST /hooks/{name}` – receives an outgoing webhook from Xperience. Records method, path, query, headers, body (base64 + UTF-8 text when valid), received time, and the signature check result: `{ checked, valid, reason }` using its **own** Standard Webhooks verification (independent of the library; HMAC-SHA256 over `{id}.{timestamp}.{body}`, `v1,` signatures, space-separated list, `whsec_` base64 secret, 5-minute tolerance). Also records duplicate `webhook-id` arrivals (flag `duplicate: true`). Applies `failNext`/`delayMs`/`responseStatus`.
- `GET /hooks/{name}/requests?since=<id>` → recorded requests in order; `DELETE /hooks/{name}/requests` clears them.
- `POST /send` – acts as an external sender calling Xperience: body `{ url, secret?, apiKey?, apiKeyHeader?: "X-Api-Key", payload (any JSON) | rawBody, messageId?, timestamp?, signature? (override, for negative tests), headers?: {} }`. Signs with Standard Webhooks headers when `secret` is given, forwards, records the exchange under `/sent`, and returns `{ status, headers, body, durationMs, messageId }`.
- `GET /sent` / `DELETE /sent`.
- `POST /send/batch` – same as `/send` with `count` and `parallelism` for rate-limit tests; returns status counts.

Keep it small and readable (single `Program.cs` plus a couple of helper files is fine). Add unit-style self-checks only if cheap; the e2e smoke spec is the main check.

## Aspire (`examples/AppHost`)

- Add the receiver as a resource (`webhook-receiver`) with an HTTP endpoint; DancingGoat waits for it only if that is cheap (it does not need it to start).
- Add Azurite via `Aspire.Hosting.Azure.Storage` (`AddAzureStorage(...).RunAsEmulator(...)`, version matching the other `Aspire.Hosting.*` = 17.0.0; check the package exists at that version with `dotnet package search` or nuget.org, otherwise the nearest 17.x and note it). Prefer fixed emulator ports so the endpoints are predictable.
- Config `Webhooks:Transport` in AppHost `appsettings.json` (env/user secrets override): `AzureStorageQueue` (default) or `Database`. Pass `KenticoLabsWebhooks__Transport` to DancingGoat. For `AzureStorageQueue`, also pass the Xperience storage keys pointing at Azurite: `CMSAzureAccountName=devstoreaccount1`, `CMSAzureSharedKey=<well-known Azurite key>`, `CMSAzureQueueEndPoint`, `CMSAzureBlobEndPoint` (the format `AccountInfo` in `Kentico.Xperience.AzureStorage` expects; look it up in the Kentico docs MCP – "Azure storage" / "Configure Azure Blob storage" – and the Azurite docs). For `Database`, do not start Azurite and pass none of those keys.
- Pass the receiver URL to tests: document `WEBHOOK_RECEIVER_URL`; in `tests/e2e/shared/config.ts` default it from the receiver's `Properties/launchSettings.json` like `appBaseUrl` does for DancingGoat. Give the receiver a fixed port in its launch settings.
- Keep the existing SQL/Mailpit/admin-client logic unchanged. Keep comments in the AppHost style (what and why, short).

## e2e helpers (`tests/e2e/shared/receiver.ts`)

Typed client for every receiver endpoint, plus `waitForRequests(name, predicate, timeoutMs)` polling helper. Follow the folder's ESLint/Prettier rules; run `npm run format`, `npm run lint`, `npm run typecheck` in `tests/e2e`.

Add a Playwright project `receiver` (`tests/e2e/receiver/*.spec.ts`) with a smoke spec: configure an endpoint with a secret, `POST /send` to the receiver's own `/hooks/{name}` (loopback) with that secret, then assert the recorded request has `signature.valid === true`; a wrong secret gives `valid === false`; `failNext: 2` returns two 500s then 200. This proves the signer and verifier agree without Xperience.

## Build constraints (important)

You are in a worktree. Build and run only `examples/WebhookReceiver` on its own (`dotnet build examples/WebhookReceiver`, `dotnet run --project examples/WebhookReceiver`). Building the AppHost also builds DancingGoat (project reference), which is fine inside your worktree, but do not run `aspire run` with DancingGoat against the shared local database: slice 1 is changing the schema. Verify the Aspire changes by building the AppHost and, if you can, `aspire run` once with DancingGoat excluded or failing harmlessly is not required – a successful AppHost build and a code read are enough; the orchestrator runs the full stack after merging.

Restore lock files with `dotnet restore --force-evaluate` for projects whose packages changed (AppHost, receiver). Run `npm ci` in `tests/e2e` if `node_modules` is missing in the worktree.

## Done when

- Receiver builds, runs, and the `receiver` Playwright project passes against a locally started receiver (start it yourself, stop it after).
- AppHost builds. `dotnet format --no-restore` clean for the receiver and AppHost (examples are excluded from formatting rules by `examples/.editorconfig`, still run it).
- Summary at the end of this file (`## Harness summary`): endpoints, ports, env vars, how to run with each transport, files changed.
- Do not commit. List every changed or new file in your final report so the orchestrator can copy them into the main checkout.

## Harness summary

Built in worktree `.claude/worktrees/agent-a71c40555188d3116` (base: initial commit). The owned files that differ in the main checkout (AppHost.cs/.csproj, `.gitignore`, `tests/e2e/README.md`, `tests/e2e/package.json`) were copied from the main checkout first, so the worktree versions apply on top of main.

### WebhookReceiver (`examples/WebhookReceiver`)

- Port: `http://localhost:54860` (fixed, `Properties/launchSettings.json`, profile `WebhookReceiver`). net10.0, no package references, no Xperience.
- Files: `Program.cs` (routes), `StandardWebhooks.cs` (own sign/verify), `FileStore.cs` (JSON files, one lock, temp-file-then-move writes, monotonic sortable IDs `yyyyMMddTHHmmssfffffffZ`), `Sender.cs` (`/send`), `Models.cs`, `README.md` (full API).
- Data: `Receiver:DataPath`, default `App_Data/receiver` (gitignored): `endpoints/{name}.json`, `hooks/{name}/{id}.json`, `sent/{id}.json`.
- Endpoints: `GET /health`; `PUT|GET|DELETE /endpoints/{name}`; `POST|PUT|PATCH|DELETE /hooks/{name}`; `GET /hooks/{name}/requests?since=`; `DELETE /hooks/{name}/requests`; `POST /send`; `POST /send/batch`; `GET|DELETE /sent`. Names: `[A-Za-z0-9._-]{1,100}`, not only dots.
- Recorded request: `id, endpoint, receivedAt, method, path, query, headers (lowercase), bodyBase64, bodyText, bodyLength, webhookId, duplicate, signature {checked, valid, reason}, response {status, body, delayMs}`.

Decisions:

- `/hooks/{name}` works without a config (200, `checked: false`); also accepts PUT/PATCH/DELETE (transformers choose the method).
- `duplicate` = an earlier arrival on that endpoint had the same `webhook-id`, retries included; tests pair it with `response.status`.
- `failNext` countdown is persisted in the endpoint file; failed responses use `failStatus` (default 500) and also apply `delayMs`.
- `/send` extras beyond the spec: `method`, `contentType`; result also has `id`, `sentAt`, `request`, `error` (`status: 0` when no response). Signs when `secret` or `signature` is given. HTTPS certificate errors accepted for loopback hosts only.
- `/send/batch`: `count` 1–10000, `parallelism` 1–100; same `messageId` for all when given (idempotency tests), else one per message; every message is recorded under `/sent`.
- `examples/WebhookReceiver/.editorconfig` sets `generated_code = false`: it is this repository's own code, so root analyzers, `dotnet format`, and nullable checks apply (with `generated_code = true` nullable annotations do not compile).

### Aspire (`examples/AppHost`)

- `webhook-receiver`: `AddDotnetProject` by path, launch profile endpoint (proxied on 54860), `WithHttpHealthCheck("/health")`. DancingGoat does not wait for it. AppHost.csproj gets a `ReferenceOutputAssembly="false"` project reference (like DancingGoat) for watch mode.
- `Webhooks:Transport` in AppHost `appsettings.json` (env `Webhooks__Transport` or user secrets override): `AzureStorageQueue` (default) or `Database`; anything else throws at startup. Passed to DancingGoat as `KenticoLabsWebhooks__Transport`.
- `AzureStorageQueue`: `AddAzureStorage("storage").RunAsEmulator(...)` (`Aspire.Hosting.Azure.Storage` 17.0.0, exists on nuget.org), session lifetime (fresh queues per run), fixed host ports blob 10100 / queue 10101 / table 10102 (off Azurite's defaults so a machine-wide Azurite can keep 10000–10002). DancingGoat gets `CMSAzureAccountName=devstoreaccount1`, `CMSAzureSharedKey=<Azurite well-known key>`, `CMSAzureBlobEndPoint=http://127.0.0.1:10100/devstoreaccount1`, `CMSAzureQueueEndPoint=http://127.0.0.1:10101/devstoreaccount1` (format from the Kentico "Azure Blob storage" docs: full endpoint URL including the account) and waits for `storage`. DancingGoat does not map its file system to Azure, so media stays local.
- `Database`: no `storage` resource, no CMSAzure keys.
- Checked with a manifest publish for both transports (`dotnet run --project examples/AppHost --no-build -- --operation publish --publisher manifest --output-path <dir>/aspire-manifest.json`; env values as above, `storage` only for AzureStorageQueue; invalid value throws). `aspire run` not done (shared database).

Run:

```powershell
aspire run                                         # AzureStorageQueue (Azurite)
$env:Webhooks__Transport = 'Database'; aspire run  # Database transport, no Azurite
```

### e2e (`tests/e2e`)

- `shared/config.ts`: `receiverBaseUrl` (`WEBHOOK_RECEIVER_URL`, default from the receiver's launch profile), `receiverServerCommand` (`E2E_RECEIVER_COMMAND`, default `dotnet run --project examples/WebhookReceiver --no-launch-profile`). `launchProfileUrl(projectPath, profile)` is shared with DancingGoat.
- `shared/receiver.ts`: typed client `receiver.{health, putEndpoint, getEndpoint, deleteEndpoint, requests, clearRequests, waitForRequests(name, predicate, timeoutMs), send, sendBatch, sent, clearSent}`, plus `hookUrl(name)`, `uniqueEndpointName()`, `newSecret()`. The `waitForRequests` predicate gets the whole recorded list.
- `playwright.config.ts`: `webServer` is now a list; the receiver is always started (unless running) with `ASPNETCORE_URLS` set to its URL (CI sets `ASPNETCORE_URLS` for DancingGoat, which it would otherwise inherit). DancingGoat is skipped when only `--project receiver` is selected (argv check), so `npm run test:receiver` needs no database. New project `receiver` (`receiver/*.spec.ts`, no browser). `tsconfig.json` includes `receiver/**`; `package.json` script `test:receiver`.
- `receiver/receiver.smoke.spec.ts`: valid signature; wrong secret → `valid: false`; `failNext: 2` → 500, 500, 200 (plus duplicate flags); signer matches the Standard Webhooks spec test vector (`msg_p5jXN8AQM9LWM0D4loKWxJek`, `v1,g0hM9SsE+OTPJTGt/tmIKtSyZlE3uFJELVlNIOLJ1OE=`).

Results: `npx playwright test --project=receiver` 4 passed against a receiver started by hand; `npm run test:receiver` 4 passed with Playwright starting and stopping it. `npm run format`, `npm run lint`, `npm run typecheck` clean. `dotnet build` of receiver and AppHost succeed; `dotnet format <project> --no-restore --verify-no-changes` clean for both.

### Files

New: `examples/WebhookReceiver/{.editorconfig, Program.cs, Models.cs, FileStore.cs, Sender.cs, StandardWebhooks.cs, WebhookReceiver.csproj, appsettings.json, Properties/launchSettings.json, README.md, packages.lock.json}`, `tests/e2e/shared/receiver.ts`, `tests/e2e/receiver/receiver.smoke.spec.ts`.

Changed: `Directory.Packages.props` (Aspire group: `Aspire.Hosting.Azure.Storage` 17.0.0), solution (add `examples/WebhookReceiver/WebhookReceiver.csproj` under `/examples/`), `.gitignore` (`examples/WebhookReceiver/App_Data/`), `examples/AppHost/{AppHost.cs, AppHost.csproj, appsettings.json, packages.lock.json}`, `tests/e2e/{playwright.config.ts, shared/config.ts, tsconfig.json, package.json, README.md}`.

Follow-ups:

- After merging, run `dotnet restore examples/AppHost --force-evaluate` and `dotnet restore examples/WebhookReceiver --force-evaluate` in the main checkout: the AppHost lock includes DancingGoat's graph, which slice 1 changes.
- DancingGoat unchanged; no overlay entry needed. D11 (`AllowInsecureTargets` in DancingGoat Development settings) is not set here.
- `docs/Contributing-Setup.md` (not owned) could mention `Webhooks:Transport` and the receiver. The CI `e2e` job will start the receiver through Playwright (`dotnet run`, Debug build) unless `E2E_RECEIVER_COMMAND` is set.

