# Security review – status

Last updated: 2026-11-25

| Part | State |
| --- | --- |
| Review (`FINDINGS.md`) | done; every finding has a decision (section "Decisions") |
| Fixes, branch `security-hardening` | implemented in four slices (incoming; secrets/permissions; logging/redaction; delivery/notifications), merged, uncommitted |
| Docs | Usage Guide, README, Contributing-Setup updated; new `docs/How-It-Works.md` (Mermaid diagrams, checked on Mermaid 10.9.1 and 11.4.1) |
| Samples | `ContactUpsertProcessor` (`UpdateExisting` off, length checks), WebhookReceiver README warning |

## Open checks

- `ContactUpsertProcessor` length limits (email 254, names 100) taken from memory of `OM_Contact` column sizes; not checked against the database.
- Incoming claim SQL, writer update path: unit tests plus e2e only; web farm behavior untested.
- Out of scope: signing token in the Azure DevOps pipeline (Tier 1 #5), CI hardening (Tier 3 #35, template).

## Behavior notes

- A queued incoming call counts as Succeeded (message ID taken) at the 202 response; a later processor failure or dead letter does not free the ID – only a dead-letter replay runs it again.
- An inline call the processor rejects frees the message ID.
- Inline timeout releases the database claim at the 503 while a processor that ignores the token may still run; processors must honour the token.
