# End-to-end tests

Playwright (TypeScript) tests against a running DancingGoat site: the live site and the Xperience administration, including this repository's admin extensions.

## Projects

| Project | Files | Purpose |
| --- | --- | --- |
| `live-site` | `live-site/*.spec.ts` | public site behavior (widgets, sections, pages) |
| `admin-setup` | `admin/auth.setup.ts` | signs in once and saves the session to `playwright/.auth/` |
| `admin-tests` | `admin/*.spec.ts` | administration behavior, starting signed in |
| `receiver` | `receiver/*.spec.ts` | the webhook receiver on its own (signer and verifier agree, simulated failures); no browser, no DancingGoat |
| `outgoing` | `outgoing/*.spec.ts` | outgoing webhooks end to end: webhooks set up in the administration, events raised by Xperience (live-site form, contact, content hub) or by DancingGoat's sample custom event endpoint, delivered to the receiver (signature, retries, Blocked, order, batches, sample transformer) |
| `incoming` | `incoming/*.spec.ts` | incoming webhooks end to end: webhooks set up in the administration, calls signed and sent by the receiver (`POST /send`) to DancingGoat's endpoint; the sample processor `dancinggoat.contact-upsert` creates contacts, checked in the Contacts application (queued and inline, 401 for unsigned / wrong / expired signatures, duplicates, API key, 413, 429, disabled 404, large body) |
| `operations` | `operations/*.spec.ts` | operations: replay and skip of the delivery that blocked a webhook, call detail with redacted credentials, the "Webhook blocked" email (Mailpit), test console (ping to the receiver, incoming signature accepted by the endpoint), dashboard counts, secret rotation (both secrets verify, then revoke) |
| `environment` | `environment/*.spec.ts` | disabled-on-restore in two phases around a DancingGoat restart with another webhooks environment name and encryption key; its tests exist only with `E2E_RESTORE_PHASE` set, see [Disabled-on-restore tests](#disabled-on-restore-tests) |

Webhook tests talk to the external system simulator (`examples/WebhookReceiver`, see its README) through `shared/receiver.ts`: configure an endpoint, point a webhook at `hookUrl(name)`, then `receiver.waitForRequests(name, predicate)`; `receiver.send(...)` posts signed incoming webhooks to Xperience.

Page objects (`admin/*Page.ts`) hold selectors for UI this repository does not own, so an Xperience update that changes markup is fixed in one place.

`admin/webhooks.spec.ts` covers the Webhooks (Labs) application (`admin/webhooksAdminPage.ts`). Its permission test creates a role and an invited user through the built-in Role management and Users applications (`admin/restrictedUser.ts`) and reads the invitation from Mailpit; tests delete the webhooks, users, and roles they create, so the CI repository keeps no test data.

Tests have a three-minute timeout so administration readiness and sign-in waits can finish before the remaining steps. Screenshot tests have a separate ten-minute timeout.

## Requirements

- A DancingGoat database with an Xperience **license**: `./scripts/Initialize-Database.ps1 -LicenseFile <path>` (see `docs/Contributing-Setup.md`). Without a license the live site returns 500 and the administration hides custom applications.
- In the Development environment the admin client runs in Proxy mode: start `npm start` in `src/Kentico.Xperience.Labs.Webhooks.Admin/Client` first, or run everything with `aspire run` (see `docs/Contributing-Setup.md`).

## Run

```powershell
cd tests/e2e
npm ci
npm run install:browsers
npm test            # all projects; starts DancingGoat and the webhook receiver unless they are already running
npm run test:admin  # admin-tests only
npm run test:receiver # receiver only; starts just the receiver (no database needed)
npm run test:outgoing # outgoing webhooks (needs DancingGoat and the receiver)
npm run test:incoming # incoming webhooks (needs DancingGoat and the receiver)
npm run test:operations # operations (needs DancingGoat, the receiver, and Mailpit)
npm run report      # open the last HTML report
```

### Webhook tests on both transports

The webhook tests (`outgoing`, `incoming`, `operations`) must pass on both queue transports. DancingGoat takes the transport from `KenticoLabsWebhooks:Transport`; the AppHost sets it from `Webhooks:Transport`. Run the stack once per transport, then every project against it, one project at a time:

```powershell
# Azure Storage Queues (Azurite)
Remove-Item Env:Webhooks__Transport -ErrorAction SilentlyContinue; aspire run   # repository root, in another terminal
foreach ($p in 'admin-tests', 'receiver', 'outgoing', 'incoming', 'operations') { npx playwright test --project=$p }

# Database table
$env:Webhooks__Transport = 'Database'; aspire run
foreach ($p in 'admin-tests', 'receiver', 'outgoing', 'incoming', 'operations') { npx playwright test --project=$p }
```
The event log entry `KenticoLabsWebhooks` / `TRANSPORT` names the transport in use. CI runs DancingGoat without `CMSAzure*` keys, so `Auto` uses the database there.

Outgoing tests raise custom events through `POST /dancinggoat-webhooks/events/{name}` (DancingGoat sample code, mapped only in Development and CI), each test with its own event name and receiver endpoint, so they don't depend on each other. They delete their webhooks; the content test deletes its testimonial permanently (recycle bin), so no test data stays in the database or the CI repository. The retry and Blocked tests wait for the default backoff (5 s, 10 s).

Incoming tests delete their webhooks and the contacts their calls created (Contacts application).

Locally tests run with one worker (`workers: 1` in `playwright.config.ts`), because Xperience continuous integration stays on there. Don't raise it with `--workers` for projects that change data: Xperience's CI repository deadlocks when a content item save (its transaction holds a table lock on `CI_FileMetadata` and waits for the repository's `serialize.lock` file) overlaps another CI-tracked change (webhook, role, user) that holds `serialize.lock` and reads `CI_FileMetadata`. SQL Server can't detect the cycle; requests time out ("Execution Timeout Expired") and DancingGoat stops answering until it restarts. The CI pipeline leaves Xperience continuous integration off when it creates the database (`Initialize-Database.ps1 -NoContinuousIntegration`), so it runs 3 workers (`process.env.CI`). Tests don't depend on CI repository files being written.

### Disabled-on-restore tests

`environment/restore.spec.ts` checks that webhooks restored into another environment are disabled there (D10). It needs a DancingGoat restart between its phases, so its tests exist only when `E2E_RESTORE_PHASE` is set (`prepare` or `verify`); `npm test` skips them. The AppHost passes `Webhooks:EnvironmentName` and `Webhooks:SecretEncryptionKey` to DancingGoat as `KenticoLabsWebhooks:EnvironmentName` and `:SecretEncryptionKey`:

```powershell
# 1. Default environment (Development): creates and enables an outgoing and an incoming webhook, checks they work
aspire run                                   # repository root, in another terminal
$env:E2E_RESTORE_PHASE = 'prepare'; npx playwright test --project=environment

# 2. Stop aspire, start it as "another environment" (other name, other encryption key), verify
$env:Webhooks__EnvironmentName = 'QA'; $env:Webhooks__SecretEncryptionKey = 'e2e-restore-test-key-0123456789abcdef'; aspire run
$env:E2E_RESTORE_PHASE = 'verify'; npx playwright test --project=environment

# 3. Back to normal
Remove-Item Env:Webhooks__EnvironmentName, Env:Webhooks__SecretEncryptionKey, Env:E2E_RESTORE_PHASE
```

The verify phase checks *Disabled here*, no delivery, 404 from the endpoint, *Regenerate signing secret*, then enables the outgoing webhook with **Enable in this environment**, regenerates its secret, sees a delivery, and deletes both webhooks. Until it runs, the prepared webhooks stay in the database and the CI repository.
Before a commit: `npm run format`, `npm run lint`, `npm run typecheck`. CI runs them on every PR, license or not.

## README screenshots

`npm run screenshots` saves the README's screenshots to `images/screenshots/<name>.png` (`screenshots.config.ts`). Run it before a PR that changes UI, review the images, and commit them; it is not part of `npm test` or CI.

- Each `screenshots/*.screenshots.ts` drives the UI (with the tests' page objects) to the state to show, waits for it with `expect`, and calls `capture(page, name, options)` from `shared/screenshot.ts`. Admin captures start signed in.
- `capture` uses a fixed 1440×900 light view with reduced motion, so content that animates in on scroll is shown at once. In the administration it cuts off the license banner and handles its inner scroll area. Options: `fullHeight` (full page, up to a height), `cropHeight`, `element` (one element).
- Content the captures need belongs in the CI repository, so every database has it. Captures that create data (imports, submissions) should run against a database you can throw away.
- Link the images from `README.md` or `docs/` with relative paths: `![Imports list](./images/screenshots/imports-list.png)`.

## CI

The `e2e` job in `.github/workflows/ci.yml` starts SQL Server and Mailpit containers in the background while it builds in Release (`.github/scripts/Start-Containers.ps1`: each image pull times out and is retried, since a job service pull cannot be), creates the database with `scripts/Initialize-Database.ps1` (restoring the committed CI repository, with Continuous Integration left off: `-NoContinuousIntegration`) (admin client embedded, no Proxy mode), and runs DancingGoat with `ASPNETCORE_ENVIRONMENT=CI` (`examples/DancingGoat/appsettings.CI.json`). It needs the license key in the `XPERIENCE_LICENSE_KEY` secret – as an Actions secret, and as a Dependabot secret for Dependabot PRs. The Kentico organization manages both for its repositories; other repositories add them as repository secrets. Without it the job's steps are skipped, as for PRs from forks. The HTML report is uploaded as the `playwright-report` artifact.

## Configuration

| Variable | Default |
| --- | --- |
| `DANCING_GOAT_BASE_URL` | `applicationUrl` of the `DancingGoat` profile in `examples/DancingGoat/Properties/launchSettings.json` |
| `ADMIN_BASE_URL` | `<base URL>/admin` |
| `E2E_WEB_SERVER_COMMAND` | `dotnet run --project examples/DancingGoat` |
| `E2E_WEB_SERVER_TIMEOUT_MS` | `180000` (also the receiver's start timeout) |
| `WEBHOOK_RECEIVER_URL` | `applicationUrl` of the `WebhookReceiver` profile in `examples/WebhookReceiver/Properties/launchSettings.json` (`http://localhost:54860`) |
| `E2E_RECEIVER_COMMAND` | `dotnet run --project examples/WebhookReceiver --no-launch-profile` (Playwright sets `ASPNETCORE_URLS` to the receiver URL) |
| `MAILPIT_URL` | `http://localhost:8025` (Mailpit API; `admin/restrictedUser.ts` reads user invitation emails, `operations` the Webhook blocked email) |
| `E2E_RESTORE_PHASE` | unset (the disabled-on-restore tests are skipped); `prepare` or `verify` runs that phase |
