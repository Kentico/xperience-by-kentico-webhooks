# WebhookReceiver

External system simulator for the webhook e2e tests. A small ASP.NET Core API with no Xperience dependency, in two roles:

- **Receiver**: records outgoing webhooks that Xperience sends, checks their Standard Webhooks signatures, and fails or delays on request.
- **Sender**: signs and posts incoming webhooks to Xperience, and records the exchange.

> [!WARNING]
> A local test tool: never deploy it or expose it outside your machine. It has no authentication: `POST /send` relays any request to any URL, and the endpoint and recording APIs return the secrets, headers, and bodies they hold.

Its Standard Webhooks code (`StandardWebhooks.cs`) is written separately from the library's on purpose, so the two cross-check each other: HMAC-SHA256 over `{webhook-id}.{webhook-timestamp}.{body}`, `v1,<base64>` signatures in a space-separated list, `whsec_<base64>` secrets, 5-minute timestamp tolerance.

## Run

- With everything else: `aspire run` (resource `webhook-receiver`).
- Alone: `dotnet run --project examples/WebhookReceiver` – `http://localhost:54860` (fixed in `Properties/launchSettings.json`; the e2e tests read it from there).
- From the e2e tests: Playwright starts it unless it is already running (`tests/e2e/README.md`).

Recordings are JSON files under `Receiver:DataPath` (default `App_Data/receiver` in this folder, ignored by git): `endpoints/{name}.json`, `hooks/{name}/{id}.json`, `sent/{id}.json`. IDs are UTC timestamps (`20261124T1710282165453Z`), so name order is arrival order. Delete the folder to start clean.

## Endpoints

Endpoint names: letters, digits, `.`, `_`, `-` (up to 100). JSON uses camelCase.

| Method and path | Purpose |
| --- | --- |
| `GET /health` | `{ "status": "ok" }` |
| `PUT /endpoints/{name}` | Configure a receiving endpoint: `{ secret?, failNext?, failStatus? = 500, delayMs? = 0, responseStatus? = 200, responseBody? }`. Replaces the previous config. |
| `GET` / `DELETE /endpoints/{name}` | Read (includes the remaining `failNext`) or remove the config |
| `POST /hooks/{name}` (also `PUT`, `PATCH`, `DELETE`) | Receives a webhook. Records it, then answers: `failStatus` while `failNext` > 0 (counting down), else `responseStatus`; body `responseBody` or a small JSON default; after `delayMs`. Works without a config (200, signature not checked). |
| `GET /hooks/{name}/requests?since=<id>` | Recorded requests in arrival order, after `since` when given |
| `DELETE /hooks/{name}/requests` | Clear them |
| `POST /send` | Send to Xperience (see below); returns the `/sent` record |
| `POST /send/batch` | `/send` body plus `count` (1–10000) and `parallelism` (1–100); returns `{ count, statusCounts: { "200": n, ... }, errors, durationMs }` |
| `GET /sent?since=<id>` / `DELETE /sent` | Messages sent so far, or clear them |

A recorded request has `id`, `endpoint`, `receivedAt`, `method`, `path`, `query`, `headers` (lowercase names), `bodyBase64`, `bodyText` (null when not UTF-8), `bodyLength`, `webhookId`, `duplicate`, `signature`, and `response` (`status`, `body`, `delayMs`).

- `signature`: `{ checked, valid, reason }`. Without a secret: `checked: false`, `valid: null`. Reasons: `Valid`, `Missing webhook-id header` (and the other two headers), `Timestamp is too old` / `too new`, `No matching v1 signature`.
- `duplicate: true` when an earlier request on the same endpoint had the same `webhook-id`. Retries keep the id, so a retry after a simulated failure is flagged too; compare with `response.status`.

`/send` body: `{ url, method? = "POST", secret?, apiKey?, apiKeyHeader? = "X-Api-Key", payload? (any JSON) | rawBody?, contentType? = "application/json", messageId?, timestamp? (Unix seconds), signature?, headers? }`.

- With `secret`, it adds `webhook-id` (`messageId`, default a new `msg_...`), `webhook-timestamp` (default now), and `webhook-signature`. `signature` replaces the computed value (negative tests); `timestamp` lets a test send a stale message.
- `rawBody` is sent byte for byte (UTF-8), so tests control exactly what is signed.
- Returns `{ id, sentAt, messageId, request, status, headers, body, durationMs, error }`. `status` is 0 and `error` is set when no response arrived.
- HTTPS certificates are validated, except for loopback hosts (the local development certificate).

The typed client for tests is `tests/e2e/shared/receiver.ts`.
