# Security review – findings

Branch reviewed: `template-update` (2026-11-24). Fixes go on a new branch after merge.
Method: 5 area reviewers (incoming, outgoing/SSRF, admin UI/permissions, secrets/data/SQL, CI/supply chain); lead re-checked Tier 1 and most Tier 2 items against code. IDs: IN/OUT/ADM/SEC/SUP = reviewer area.

## Decisions (user, 2026-11-24)

Tier 1:

1. Credential header: sender redacts the webhook's own auth header + `Authorization` (`[redacted]`, name kept) before recording request headers, whatever `RedactedHeaders` says. Add test.
2. Permissions: remove the `Webhooks.ManageSecrets` permission. Update covers everything Manage secrets gated (generate/rotate/revoke secrets, set target credential, test console signing with stored secret, auth tabs). Update is treated as a trusted admin permission. Update docs permission table; remove server-side Manage secrets checks and related e2e.
3. Encryption key: `SecretEncryptionKey` required (options validation at startup, no `CMSHashStringSalt` fallback). DancingGoat gets a hardcoded committed key (local example only). Library not public yet: no existing installs, no migration. Secrets regenerate after a restore into another environment (current "cannot be decrypted" behavior). Docs: key per environment, kept out of source control. No SaaS-specific docs (appsettings today, Key Vault on Kentico roadmap).
4. Incoming order: exists/enabled → IP allowlist → header checks (id, timestamp in tolerance, signature present; API key auth complete) → Content-Length → per-client-IP limiter for unauthenticated attempts → bounded body read (small initial buffer, read deadline) → HMAC → per-webhook rate limit (authenticated calls only). Unauthenticated rejects: counter/sampled row, no body. Client IP comes from `Connection.RemoteIpAddress`; proxies handled by standard ASP.NET Core forwarded headers middleware (docs link to <https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/proxy-load-balancer>), no library-specific handling.
5. Signing token: out of scope.

Tier 2:

6. Header redaction: fixed always-redacted list (`Authorization`, `Proxy-Authorization`, `Cookie`, `Set-Cookie`, `webhook-signature`, `X-Api-Key`, webhook's own credential header), no option. (Signature and `X-Api-Key` kept from the old default list during implementation.) Remove `RedactedHeaders` and `RedactedFields`. Document `CallLogInfo` `Insert.Before` hook for custom redaction. Test console shows the saved call log row (one path). Also: replace `IEventLogService` (`Logging/WebhooksEventLogger.cs`) with `ILogger` (Xperience event log sink is the recommended approach).
7. Moot: `RedactedFields` removed in 6.
8. Pkcs: no change. Consumers pin transitive packages themselves; handled like Xperience core libraries.
9. `AllowInsecureTargets`: no change. User's responsibility.
10. Capability URLs: mask query string values in call log URLs; document target URL is visible to View users, use the target credential for secrets. URL stays in CI/CD.
11. Dedupe: atomic claim (unique index WebhookID + MessageID) before processing; keep scope + in-flight slot until processor task ends; document processors must honour the cancellation token.
12. Test console: default selection `webhook.ping`; every test console send gets `"test": true` in the envelope; realistic samples stay.
13. Email links: remove `AdministrationUrl` option and `WebhookAdminLinks.Remember` (request host). Use Xperience's service domain. Decompiled 31.10.3: no `$$ServiceDomain$$` replacement exists (placeholders are `{{Name}}`); custom notifications get no automatic domain. Built-ins use `CMS.Helpers.Internal.ISystemEmailDomainProvider.GetDomain()` (host only; `SystemEmailOptions.ServiceDomain`, else request host if it matches non-`*` AllowedHosts, else "") + `IAbsoluteUrlBuilder` (scheme from `UrlResolveOptions.UseSSL`). Admin path fixed at `admin`. Options: (b) inject those `.Internal` services; (c) public `IOptionsMonitor<SystemEmailOptions>.ServiceDomain` + `UrlResolveOptions.UseSSL` (loses request-host fallback, which never applies to background sends). No domain → still send, links empty, throttled log error, docs say set `ServiceDomain`. Decision: (c) public options.
14. Backlog: `MaxPendingDeliveriesPerWebhook` (default 10,000; drop + log over cap); purge blocked webhooks' pending deliveries after call log retention.
15. Remove `cms.eventlog` from default `AllowedObjectTypes`; document that retention bounds stored payloads (no GDPR collector/eraser for now).
16. Shared storage account across environments: document as not supported. No code change.

Tier 3:

17. SSRF extra ranges (6to4, Teredo, NAT64 local, 168.63.129.16): skip. Targets are mostly well-known SaaS; existing private/metadata checks stay.
18. Validation error IP echo: no change.
19. Set `UseProxy = false` on the sender handler; document.
20. Named client `HttpClient.Timeout = Infinite` (per-request timeout already applies); document `MaxConcurrentSends`.
21. Batch `webhook-id` = `msg_` + first 16 bytes of SHA-256 over all member IDs, hex (36 chars, same as single IDs; columns are 100).
22. Document queue trust boundary (storage key / DB write access = can inject queued incoming calls). No message HMAC.
23. AES-GCM associated data = object type + GUID + column. No migration.
24. Document: settings JSON is not for secrets.
25. Docs: PowerShell one-liner for a random 32-byte base64 key.
26. Blob purge: document only (purge scans first 2000 blobs; recommend an Azure Storage lifecycle policy on the `<prefix>-incoming` container). No code change.
27. Strip `Authorization`, `Proxy-Authorization`, `Cookie`, API key header for inline processors too (same as queued).
28. Document: processor `Rejected` reason goes to the sender verbatim.
29. `ContactUpsertProcessor`: `UpdateExisting = false` default, length checks, trust comment.
30. Usage Guide `ChatMessageTransformer`: post selected fields only.
31. `examples/WebhookReceiver` README: local test tool, never deploy.
32. Docs: `UseForwardedHeaders` before `UseKentico` + Microsoft link; incoming endpoint HTTPS only; API key webhooks have no replay protection, recommend IP allowlist.
33. Test console signing audit: no change.
34. Admin user list for View users: no change.
35. CI items: out of scope (template).

## Tier 1 – fix before release

| # | Issue | Refs | Fix |
| --- | --- | --- | --- |
| 1 | Outgoing target credential with auth type **Header** (custom name) stored in plain text in call log (failed deliveries) and test console result. View-only users can read it. Contradicts Usage Guide "secrets never appear in the call log". Default redaction only covers `X-Api-Key`. (SEC-1, OUT-1, ADM-2) | `Outgoing/Delivery/WebhookRequestSender.cs:107,262`, `Logging/WebhookCallLogRedactor.cs:46` | Always redact `HeaderName(webhook)` + `Authorization` in sender before building `RequestHeaders` (mirror incoming `RedactCredentials`). Add test. |
| 2 | **Update** permission alone can steal/redirect stored credential: change Target URL (General tab) to own server, or switch Bearer→Header with chosen name (no Manage secrets check when credential not re-entered), then Send in test console. Incoming: Update alone can change auth type, API key header name, clear IP allowlist. (OUT-2, ADM-1, ADM-3) | `UIPages/Outgoing/OutgoingWebhookPages.cs:77,326-339`, `UIPages/Incoming/IncomingWebhookPages.cs:257-274`, `UIPages/TestConsole/WebhookTestConsolePage.cs:81` | Require Manage secrets to change target URL host, target auth type/header name (when credential set), incoming auth type/header/allowlist. Or clear credential when target origin changes. |
| 3 | Default encryption key falls back to `CMSHashStringSalt`, which is normally committed in `appsettings.json` and equal across environments → repo + DB copy decrypts all secrets. Only an event log warning. Docs don't say to keep `SecretEncryptionKey` out of source control. (SEC-2, SUP-8a) | `Security/WebhookSecretProtector.cs:72-74`, `KenticoLabsWebhooksModule.cs:87-91`, `docs/Usage-Guide.md:50,56,341` | Require `SecretEncryptionKey` outside Development (fail startup) or explicit opt-in to fallback; admin UI warning; docs: Key Vault/env var, random 32+ bytes. |
| 4 | Pre-auth DoS on incoming endpoint (attacker knows webhook GUID, no secret): (a) buffer pre-allocated from claimed `Content-Length` (up to 100 MB per webhook) + slow-drip body holds it; (b) every reject (disabled, 413, 429, 401) writes a call log row + `UpdateLastCall`; 401 rows keep 16 KB body; (c) IP allowlist runs after rate limit, body read and auth; (d) shared per-webhook rate limit consumed before auth → real sender gets 429. (IN-1..4) | `KenticoLabsWebhooksEndpointRouteBuilderExtensions.cs:98`, `Incoming/Pipeline/IncomingWebhookRequestHandler.cs:82-128,201-228`, `IncomingWebhookServices.cs:31-38` | Small initial buffer (grow / ArrayPool); body read deadline; allowlist check right after enabled check; count only authenticated calls toward webhook budget + separate per-IP limiter for failures; no/aggregated log rows for 413/429/disabled; no body on 401/403 rows; skip `UpdateLastCall` on unauth rejects. Fix docs line 343 (limiter does not use client IP). |
| 5 | Code-signing Key Vault token available to whole `dotnet build` (npm ci + webpack + all MSBuild targets) on any manually queued branch; passed on command line. (SUP-1; template-wide, not repo-specific) | `.azuredevops/pipelines/build-and-release.yml:75-92`, `Directory.Build.targets:12` | Out of scope: known, being fixed outside this review. |

## Tier 2 – should fix

| # | Issue | Refs | Fix |
| --- | --- | --- | --- |
| 6 | Setting `RedactedHeaders` replaces defaults → `Authorization`, `Cookie`, `webhook-signature` stop being redacted. (SEC-4, IN-10) | `WebhookCallLogRedactor.cs:29`, `KenticoLabsWebhooksServiceCollectionExtensions.cs:175` | Union configured list with defaults. |
| 7 | Body redaction fails open: duplicate JSON keys throw `ArgumentException` (not caught) → row dropped + event log entry per request; any `JsonException` returns raw unredacted body. (IN-7, lead) | `Logging/WebhookCallLogRedactor.cs:85-102` | Catch all parse errors; on failure store placeholder, not raw body. |
| 8 | Published package resolves vulnerable `System.Security.Cryptography.Pkcs` 10.0.0 (GHSA-846f-f764-76mx High, GHSA-2fmv-rv2c-59x7); pin in root props not applied because transitive pinning off for `src/`. (SUP-2) | `Directory.Packages.props:7,35-38`, `src/.../packages.lock.json:851-854` | Direct `PackageReference` or enable transitive pinning for `src/`; fail CI on NU1903/NU1904. |
| 9 | `AllowInsecureTargets` disables all SSRF checks with no environment guard; test console returns up to 4000 chars of response → readable SSRF for Update users if left on. (OUT-6, SUP-9) | `Security/WebhookTargetUrlValidator.cs:69,86`, `KenticoLabsWebhooksOptionsValidator` | Refuse/warn outside Development; still block link-local/metadata in insecure mode. |
| 10 | Capability URLs (Slack/Teams/`?code=`) treated as non-secret: plain in CI repository, change history, every call log row, listing, shown to View users. (SEC-3, OUT-10, ADM-6) | `Data/OutgoingWebhookInfo.cs:30-71`, `WebhookCallLogWriter.cs:132-135` | Mask query/path in logs and UI for non-Manage-secrets users; option for encrypted "secret URL"; at least document. |
| 11 | Duplicate detection races: in-flight slot released before Succeeded row written; per-instance only; failed log write loses dedupe. Processor timeout leaves processor running on disposed scope while retry starts. (IN-5, IN-6) | `IncomingWebhookRequestHandler.cs:66-73,134-145`, `IncomingWebhookServices.cs:114-121,152-156` | Atomic claim (unique index WebhookID+MessageID) before processing; keep scope + slot until task ends; document token honouring. |
| 12 | Test console sends realistic signed events (`object.deleted` contact id 1, `form.submitted`) with production secret and no test marker. (OUT-3) | `Operations/WebhookTestConsoleService.cs:41-91,204-214` | Default to `webhook.ping`; add `webhook-test` header / `"test": true`. |
| 13 | Notification email links use last seen `Request.Host` when `AdministrationUrl` unset (+ `AllowedHosts: *`) → host header poisoning of "webhook blocked" emails; placeholders skip HTML encoding. (ADM-4) | `Operations/WebhookAdminLinks.cs:30-34`, `Operations/WebhookBlockedNotification.cs` | Require `AdministrationUrl` for emails or validate host; keep encoding. |
| 14 | Unbounded growth: anonymous form/contact activity × subscriptions; in-memory buffer unbounded; pending rows of Blocked webhooks never purged (PII kept indefinitely). (OUT-4, SEC-5) | `Outgoing/Delivery/WebhookDeliveryBuffer.cs:159`, `Operations/WebhookMaintenanceService.cs:81-88` | Cap buffer + pending rows per webhook; max age for blocked backlog. |
| 15 | No GDPR personal data collector/eraser for envelopes, call log bodies, queue rows, blobs; default `AllowedObjectTypes` includes `om.contact` and `cms.eventlog` (IPs, user names, exception text to third parties). (SEC-5, OUT-9) | `KenticoLabsWebhooksOptions.cs:28` | Drop `cms.eventlog` from defaults; add collector/eraser or document gap. |
| 16 | Environments sharing a storage account with default `QueueNamePrefix` consume each other's messages (same GUIDs after CI/CD). Medium confidence; SaaS not checked. (SEC-7) | `Transport/WebhookQueueNames.cs`, `IncomingWebhookWorker.cs:45` | Environment in default prefix or message; reject mismatch; document. |

## Tier 3 – hardening / docs

- SSRF validator gaps: 6to4 `2002::/16`, Teredo `2001::/32`, NAT64 local `64:ff9b:1::/48`, Azure WireServer `168.63.129.16`, no port restriction (OUT-7). Error messages echo resolved private IPs / socket errors (OUT-8). System proxy conflicts with IP pin; set `UseProxy=false` (OUT-5).
- `HttpClient.Timeout` (100 s) cuts per-webhook timeouts up to 300 s, wrong error text; slow receiver can hold global send slots (OUT-11). Batch `webhook-id` can repeat with different members (OUT-12).
- Queue messages unauthenticated (storage access = auth bypass) – document trust boundary, optional HMAC (SEC-6). AES-GCM associated data not bound to row/column (SEC-9). Settings JSON plain text – document or add secret settings attribute (SEC-10, ADM-8). Key entropy only length-checked (SEC-11). Blob purge only scans first 2000 blobs (SEC-8).
- Inline processors get unredacted `Authorization`/`Cookie`/API key headers; queued ones don't – make consistent (IN-10). Processor `Rejected` reason returned verbatim to sender – document.
- Sample `ContactUpsertProcessor`: default `UpdateExisting=false`, length checks, trust comment (IN-9, SUP-10). Usage Guide `ChatMessageTransformer` posts whole `Envelope.Data` to chat – use selected fields (SUP-8d). `examples/WebhookReceiver` README: "test simulator, never deploy" (OUT-13).
- Docs: `UseForwardedHeaders` before `UseKentico`; warn `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` makes allowlist spoofable; incoming endpoint HTTPS only (SUP-8b,c). API key webhooks have no replay protection – document, recommend allowlist (IN-8).
- Test console signing with stored secret not audited – add event log entry (ADM-5). View users can list all admin users via notification user selector (ADM-7).
- CI/repo: pin actions to SHAs + images by digest, `persist-credentials: false` (SUP-4); require ≥1 approval + code owner on `main`, repo default workflow permissions read, disable Actions PR approval (SUP-3); pin Node/nuget.exe in ADO, scope `DOTNET_ROLL_FORWARD` (SUP-6); DancingGoat npm lock file + `min-release-age` (SUP-7).

## Accepted as is (reviewed, no change)

- Committed local dev credentials (SQL `sa`, admin `Pass@12345`, Management API secret, Azurite key) – per AGENTS.md; nothing reaches the package (SUP-11).
- License secret in Dependabot e2e runs – mitigated by cooldown, lock files, `ignore-scripts` (SUP-5).
- Test console signing arbitrary bodies for Manage secrets users – by design (ADM-5, audit only).
- Queue access = trusted infrastructure (SEC-6, document only).

## Checked and sound

SQL all parameterized; Standard Webhooks signing/verification correct (constant time, rotation, timestamp window both ways); API keys 32 random bytes, SHA-256, fixed-time compare; AES-256-GCM + HKDF; secret columns excluded from CI repository/serialization and masked in change history; SSRF: no redirects, no cookies, URL re-validated per send, connect pinned to validated IPs (DNS rebinding closed), private/metadata ranges blocked, userinfo rejected; all `[PageCommand]`s have server-side permissions, no IDOR, no mass assignment; credential write-only in UI; no `dangerouslySetInnerHTML`; incoming 404 identical for unknown/disabled, no exception text in responses; System.Text.Json only, no polymorphic types; object payloads exclude `SensitiveColumns`; GitHub Actions: no `pull_request_target`, `contents: read`, fork PRs get no secrets; nuget source mapping, lock files, npm `ignore-scripts` + `min-release-age`; git history has no real secrets.
