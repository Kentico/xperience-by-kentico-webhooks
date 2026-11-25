# Webhooks – status

Last updated: 2026-11-24 (slice 6)

| Slice | Spec | State |
| --- | --- | --- |
| 1 Foundation core | `implementation-spec-1.md` | done; 171 unit tests pass, installer verified idempotent (agent report; build + tests re-run by orchestrator) |
| 2 Test harness | `implementation-spec-2.md` | done; merged from worktree. Orchestrator ran `aspire run`: dancinggoat, webhook-receiver, storage (Azurite) healthy; receiver + admin e2e 8/8 pass |
| 3 Admin UI foundation | `implementation-spec-3.md` | done (agent report); 207 unit tests, admin e2e 9/9, screenshots regenerated. 7 new secret-hint columns for 3b listed in the spec UI summary |
| 3b Generated Info classes | `implementation-spec-3b.md` | done; module `CMS.Labs.Webhooks` (template v1.1.2 naming; legacy rename code removed), classes from `scripts/Generate-WebhookClasses.ps1` (built-in generator, dev mode via env var). Orchestrator re-ran build + 210 unit tests; admin e2e 9/9 (agent report) |
| 4 Outgoing pipeline | `implementation-spec-4.md` | done (agent report); 257 unit tests; outgoing e2e 8/8 on AzureStorageQueue and Database; admin + receiver e2e pass. Deviations in spec 4 Outgoing summary (D6 keys from config, Blocked keeps events) |
| 5 Incoming pipeline | `implementation-spec-5.md` | done (agent report); 298 unit tests; incoming e2e 10/10 on AzureStorageQueue and Database; outgoing, admin, receiver e2e pass on both (one project at a time). Flaky role-permission e2e fixed (admin-tests 3 runs green). Endpoint needs `app.MapKenticoLabsWebhooks()`; details in spec 5 Incoming summary |
| 6 Operations | `implementation-spec-6.md` | done (agent report); 341 unit tests; e2e one project at a time on AzureStorageQueue and Database: admin-tests 9, receiver 4, outgoing 9, incoming 11, operations 7 (counts incl. setup); D10 `environment` prepare/verify passed (Azure). Parallel pass with Xperience CI off (`--workers=3`) 37 passed. Details in spec 6 Operations summary. Orchestrator final check: build, format, e2e lint/typecheck/prettier clean; 341 unit tests; e2e one project at a time on AzureStorageQueue 40/40 (admin-tests 9, receiver 4, outgoing 9, incoming 11, operations 7); Database 40/40 (same split). Polish after review: incoming listing column widths, test-console error punctuation, dashboard merges deleted webhooks into one row per direction (342 unit tests; admin-tests + operations e2e re-run green; screenshots regenerated) |

## Open checks

- Multi-instance behavior (web farm signals, queue claims): needs a deployed QA environment; not testable locally.
- Kentico SaaS: not verified.
- E2E hang (DancingGoat stops answering, "Execution Timeout Expired") is an Xperience CI repository deadlock, not webhook code (thread stacks 2026-11-24): a content item save holds its transaction's table X lock on `CI_FileMetadata` and waits for the CI `serialize.lock` file; another request holding `serialize.lock` reads `CI_FileMetadata`. Locally `workers: 1` (CI on). User decision (slice 6): the GitHub Actions e2e job runs `--kxp-ci-disable` after the database restore and Playwright uses 3 workers when `CI` is set; a local parallel pass with CI off (37 tests, 3 workers) passed. Not yet run in GitHub Actions. Usage Guide "Known issues" documents it.
- D10 e2e (`environment` project) needs two AppHost restarts; run by hand (tests/e2e README), not in CI.
- Incoming dead-letter replay has no e2e (unit tests only).
- Incoming rate limit and in-flight duplicate check are per instance (web farm untested).
- Admin e2e permission test needs Mailpit (invitation email): locally the machine-wide one, in CI the service container (`MAILPIT_URL`). Not yet run in CI.
- New CIRepository files to commit with the code: `@global/cms.notificationemail/kenticolabswebhooks_webhookblocked.xml`, `@global/cms.scheduledtaskconfiguration/kenticolabswebhooks_maintenance.xml`.
- `System.Security.Cryptography.Pkcs` NU1902/NU1903 warnings on the Admin project (pre-existing from template; transitive pin applies only to tests).

## Pending decisions

- Report the Xperience CI repository lock-order deadlock (FileLock `serialize.lock` vs. `CI_FileMetadata` table lock) to Kentico? User's call (outward-facing). Evidence: orchestrator scratchpad `stacks.txt` excerpt in PLAN slice log. CI stays enabled for webhook types (D15).
