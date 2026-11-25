# Slice 3 – Admin UI foundation

The "Webhooks (Labs)" admin application with built-in UI page templates for webhook management, plus browser tests and README screenshots. Custom React pages (call log detail, test console, dashboard) are slice 6. Read `PLAN.md`, `source-plan.md` ("Admin UI", "Security", "Auditing"), and the `## API summary` in `implementation-spec-1.md` first.

## Design references

- Consult `..\xperience-by-kentico-admin-design-components` for admin UI design tokens and component examples: its `AGENTS.md`, `registry.json`, `previews/*.png`, `src/components/**` (`.stories.tsx` for props), `src/styles/tokens.css`. Use packaged `@kentico/xperience-admin-components` components and the tokens for any custom client code; copy a component only when the package does not cover the need. Never hardcode colors.
- Built-in page templates (listing, edit, side navigation, model edit) first; React only where a built-in page cannot do the job (show-once secret result may need a small custom template or a page command + dialog: decide).
- `..\xperience-by-kentico-simple-stats` for Labs admin app conventions (application registration, "(Labs)" naming, client project, e2e and screenshot setup).
- Kentico docs MCP: "Admin UI customization", "UI pages", "Listing UI page", "Edit UI page", "UI permissions", "Custom permissions", "UI forms", "Form components".

## Ownership

- `src/Kentico.Xperience.Labs.Webhooks.Admin/UIPages/**`, `Client/**`, admin-related registration in `WebhooksAdminModule.cs`; small additions elsewhere in `src/` only when the UI needs a query or service (keep slice 1 contracts stable; note any change).
- `tests/e2e/admin/**`, `tests/e2e/screenshots/**`, `README.md` screenshot section, `docs/Usage-Guide.md` admin section.
- Remove the template sample (`UIPages/CustomTemplate`, `Client/src/custom-layout`, `tests/e2e/admin/custom-template.spec.ts`, `customTemplatePage.ts`) and the custom UI category.

## Contents

1. **Application**: "Webhooks (Labs)", Development category (built-in category constant), route `webhooks`, suitable icon. Global. Permissions View/Create/Update/Delete + custom `Webhooks.ManageSecrets`, `Webhooks.Replay` (registered so they appear in Roles → permissions for the app).
2. **Navigation**: app root → side navigation or two listings: "Outgoing webhooks", "Incoming webhooks" (outgoing first; it ships first). Leave a clear spot for slice 6 pages (Dashboard, Call log, Test console).
3. **Listings**:
   - Outgoing: name, target host, events, transformer, enabled, status (Active/Blocked tag), failure count, last delivery. Filter by status/enabled.
   - Incoming: name, processor, enabled, last call, last status. Filter by status.
   - Create, edit, delete actions gated by permissions; delete with confirmation.
4. **Create/edit (both types)**: side navigation per webhook with tabs: General, Filters (outgoing only), Authentication, Notifications (outgoing only), Settings (processor/transformer settings, D9), Call log (placeholder listing over `CallLog` filtered to the webhook; full viewer in slice 6), Change history (listing over `ChangeHistory`, newest first, showing user, action, time, field diffs).
   - Processor/transformer dropdowns from `IWebhookComponentRegistry`.
   - Outgoing Filters: event types (D5 list, multi-select), content types, channels, workspaces (multi-selects from Xperience data), object types (from `AllowedObjectTypes`), forms.
   - Validation: unique code name; target URL through `IWebhookTargetUrlValidator` (message on failure); rate/size limits positive; IP allowlist CIDR parse.
   - Incoming General shows the endpoint URL (`{site}/webhooks/in/{guid}`) read-only with copy.
5. **Secrets**: "Generate secret" / "Rotate secret" (Authentication tab) behind `Webhooks.ManageSecrets`. Shows the value once (signing secret `whsec_...` or API key) with copy; afterwards only "set on <date>" and the last 4 characters. Rotation keeps the previous signing secret active for a window (default 24 h, from options) – store and expire it; slice 6 adds the full rotation UX if this slice keeps it minimal. Outgoing target credential (bearer/basic/header value) is write-only: entering a new value replaces it; never displayed.
6. **Notifications tab**: "Notify when blocked" user multi-select (stored for slice 6).
7. **Enable/disable** toggle; enabling stores `EnabledEnvironment` (D10).

## Tests and screenshots

- Playwright under `tests/e2e/admin/`: app visible in Development with "(Labs)" suffix; create, edit, delete for both types; validation errors (bad URL, http URL is allowed only because DancingGoat Development sets `AllowInsecureTargets`, so test a non-URL); generate secret shown once (not visible after reload); change history rows appear for create/update/rotate; a role without ManageSecrets cannot generate (create a test role/user through the UI or management MCP and clean up). Tests clean up the webhooks they create so the CIRepository does not keep test data; revert any CIRepository files tests leave behind.
- Update `tests/e2e/screenshots/admin.screenshots.ts` (README screenshots, see "README screenshots" in `tests/e2e/README.md`): outgoing list, outgoing edit (General + Filters), incoming edit with endpoint URL, show-once secret. Run `npm run screenshots`, look at the images, reference them in `README.md`.
- Client lint/format/typecheck per AGENTS.md if `Client/` changes.

## Run

`aspire run` from the repo root (watch mode optional: see AGENTS.md). The aspire MCP tools list resources, show logs, and restart. Stop it when done. If a `webhook-receiver` resource exists (slice 2), it is unused here.

## Done when

- Build, unit tests, `dotnet format --no-restore` pass; client and e2e lint/format/typecheck pass.
- Admin Playwright project passes; screenshots regenerated and inspected.
- Append `## UI summary` to this file: page classes, routes/slugs, how D9 was solved, anything slice 6 hooks into.
- Do not commit.

## UI summary

Done 2026-11-24. Built-in page templates only, plus two small React form components. Template sample removed (`UIPages/CustomTemplate`, `Client/src/custom-layout`, `custom-template.spec.ts`, `customTemplatePage.ts`, custom UI category).

### Application and routes

`UIPages/WebhooksApplicationPage.cs`: `[UIApplication]` "Webhooks (Labs)", identifier `Kentico.Xperience.Labs.Webhooks.Application`, slug `webhooks`, `BaseApplicationCategories.DEVELOPMENT`, `Icons.IntegrationScheme`, `SECTION_LAYOUT`. `[UIPermission]`: View, Create, Update, Delete, `Webhooks.ManageSecrets` ("Manage secrets"), `Webhooks.Replay` ("Replay deliveries"); all show in Role management. All page classes are `internal`.

| Route (`/admin/webhooks/...`) | Class | Template |
| --- | --- | --- |
| `outgoing` (nav order 200) | `Outgoing.OutgoingWebhookListingPage` | Listing |
| `outgoing/create` | `OutgoingWebhookCreatePage` (`ModelEditPage`; Submit/Change need Create) | Edit |
| `outgoing/{id}` | `OutgoingWebhookEditSection : EditSectionPage<OutgoingWebhookInfo>` | Section layout |
| `outgoing/{id}/general`, `filters`, `authentication`, `notifications`, `settings` | `OutgoingWebhook{General,Filters,Authentication,Notifications,Settings}Page` | Edit |
| `outgoing/{id}/call-log`, `change-history` | `OutgoingWebhookCallLogPage`, `OutgoingWebhookChangeHistoryPage` | Listing |
| `incoming` (nav order 300) | `Incoming.IncomingWebhookListingPage` | Listing |
| `incoming/create`, `incoming/{id}`, then `general`, `authentication`, `settings`, `call-log`, `change-history` | `IncomingWebhook*Page`, `IncomingWebhookEditSection` | as above |

Orders: `WebhooksNavigationOrder` (DASHBOARD 100, OUTGOING 200, INCOMING 300, CALL_LOG 400, TEST_CONSOLE 500; gaps for slice 6) and `WebhookTabOrder` (General 100 … Change history 700). Shared bases in `UIPages/Shared`: `WebhookTabEditPage<TInfo,TModel>` (model from the info; `ApplyModel` returns an error or null; reloads the info before applying; `OnSaved` hook), `WebhookSettingsEditPage<TInfo>`, `WebhookChangeHistoryListingPage`, `WebhookCallLogListingPage`, `WebhookListingCells`, option providers, validation rules, `BooleanWhereConditionBuilder`.

### Decisions

- **Forms are model-based** (`ModelEditPage`), not UI forms on the classes: the installer creates the classes in code, so fields stay in C# models (`OutgoingWebhookModels.cs`, `IncomingWebhookModels.cs`). JSON list columns (event types, filters, notified users) map to `IEnumerable<string>` general selectors through `Data/WebhookCodeNameList`.
- **D9 Settings tab = form built at runtime from the settings type** (the preferred option). `WebhookSettingsEditPage` is a `ModelEditPage<object>` whose `Model` is the deserialized instance of the component's `SettingsType`; `IFormItemCollectionProvider.PrepareFormItems` and the binder use the runtime type, so the settings class's own editing component and validation attributes render and validate. Saved with `WebhookSettingsSerializer`. No settings type: read-only "has no settings" field, no Save. Unregistered component or unreadable JSON: callout. Verified with a temporary DancingGoat processor (text + checkbox settings; saved, reloaded, history row "Settings: {…}"), removed afterwards. The slice 4/5 samples (D12) exercise it end to end.
- **Show-once secret = custom form component + form component command.** `UIPages/FormComponents/WebhookSecretComponent.cs` (`[WebhookSecretComponent(SecretKind = SigningSecret|ApiKey)]`, client `WebhookSecretFormComponent.tsx`) shows only state (set on date, last 4 characters, previous valid until). Its `[FormComponentCommand] Generate` checks `Webhooks.ManageSecrets` with `IUIPermissionEvaluator`; `Security/WebhookSecretManager.Generate` saves the webhook (change history `SecretRotated`) and returns the value once; the client shows it with Copy and a warning, never in the form value. Rotation moves the current value to `…Previous` with expiry now + `KenticoLabsWebhooksOptions.SecretRotationWindow` (new option, default 24 h, validated not negative). The component finds its webhook through the page model (`IWebhookSecretHost`: kind + ID) in the form context. The button is disabled without the permission.
- **Target credential** (outgoing Authentication tab): password field, write-only. A non-empty value is encrypted by `WebhookSecretManager.SetTargetCredential`; auth type None clears it; both need Manage secrets (else a save error). The field is emptied after save; its explanation shows "set on <date>".
- **Validation**: field rules `WebhookTargetUrlValidationRule` (`IWebhookTargetUrlValidator`), `IpAllowlistValidationRule` (`Security/IpAllowlist`, reusable by slice 5 for matching), `CustomEventNamesValidationRule`; code name format (`CodeNameValidationRule`), lengths, number ranges (0 = configured default; attempts ≤ 100, timeout ≤ 300 s, payload ≤ 100 MB). Unique code name, registered processor/transformer, and enum values are checked on save (error message).
- **Enabled / D10**: General shows Enabled as "enabled in this environment" (`WebhookListingCells.IsEnabledHere`: Enabled and `EnabledEnvironment` equals the current `EnvironmentName`; empty counts as another environment). Checking it sets `Enabled` + `EnabledEnvironment`; unchecking an enabled-here webhook clears both; saving other fields never enables. A callout explains webhooks enabled elsewhere; the listing shows "No (enabled in X)".
- **Listings**: outgoing columns name, target host, events, transformer, enabled, status (SimpleStatus Active/Blocked), failures, last delivery; filters status and enabled. Incoming: name, processor, authentication, enabled, last call, last status (SimpleStatus); filters last status and enabled. Create link only with Create; delete action disabled without Delete, and the `Delete` command requires Delete; built-in confirmation.
- **Change history tab**: newest first; When, User, Action ("Secret changed" for `SecretRotated`), Changes (one line; field names humanized; secret columns collapsed to "Signing secret / API key / Target credential: changed"). Real user names are recorded (`administrator` verified by e2e).
- **Call log tab**: summary listing over `CallLog` filtered by direction + webhook ID (status, HTTP, duration, attempt, message ID, error), retention callout.
- **Incoming endpoint URL**: `Incoming/IncomingWebhookEndpoint` (`PATH_PREFIX = "/webhooks/in/"`, `ROUTE_TEMPLATE = "webhooks/in/{webhookGuid:guid}"`, `GetUrl`) on the current admin request host; shown by `CopyableTextComponent` (client `CopyableTextFormComponent.tsx`).
- `Outgoing/WebhookEventTypes`: D5 event type constants, `BuiltIn` list with display names, `CUSTOM_PREFIX`, `ParseCustomNames`, `IsValidCustomName`.

### New columns (hand-added; for the codegen step)

Added to the installer column list (`Data/WebhooksClassColumns.generated.cs`) and as properties to the Info classes (`*Info.generated.cs`, regenerated once with the old script before the codegen decision; `gen-infos.ps1` itself is unchanged). All nullable; all in `SecretColumns` (masked in history, `SensitiveColumns`) and in `SerializationSettings.ExcludedFieldNames`. The installer added them to the existing tables on start.

| Class | Column | Type |
| --- | --- | --- |
| IncomingWebhook | `IncomingWebhookSigningSecretHint` | text(20) |
| IncomingWebhook | `IncomingWebhookSigningSecretCreatedWhen` | datetime |
| IncomingWebhook | `IncomingWebhookApiKeyHint` | text(20) |
| IncomingWebhook | `IncomingWebhookApiKeyCreatedWhen` | datetime |
| OutgoingWebhook | `OutgoingWebhookSigningSecretHint` | text(20) |
| OutgoingWebhook | `OutgoingWebhookSigningSecretCreatedWhen` | datetime |
| OutgoingWebhook | `OutgoingWebhookTargetCredentialSetWhen` | datetime |

### Other changes outside UIPages/Client

- `KenticoLabsWebhooksOptions.SecretRotationWindow` (+ validator); DI `WebhookSecretManager` (internal singleton).
- `examples/DancingGoat/appsettings.CI.json`: `KenticoLabsWebhooks:AllowInsecureTargets = true` (admin e2e targets the local http receiver in CI); overlay updated.
- `Client/tsconfig.json`: removed the deprecated `baseUrl` (TypeScript 6 failed typecheck on it).

### Tests

- Unit: `tests/Kentico.Xperience.Labs.Webhooks.Tests/UIPages/WebhookAdminHelpersTests.cs` (event types, code name lists, IP allowlist, rotation, hint, D10 check, history formatting, endpoint URL).
- e2e `tests/e2e/admin/webhooks.spec.ts`, page objects `webhooksAdminPage.ts` and `restrictedUser.ts` (role through Role management, user invited through Users, invitation read from Mailpit with `shared/mailpit.ts`, `MAILPIT_URL`); every test deletes what it creates. Form fields are found by test ID = model property name; general selectors by kebab-case label (`events`).
- Screenshots `tests/e2e/screenshots/admin.screenshots.ts` → `images/screenshots/admin-{outgoing-list,outgoing-general,outgoing-filters,secret-once,incoming-general,change-history}.png`, referenced in README.

### For slices 4–6

- Slice 6: add Dashboard / Call log / Test console under `WebhooksApplicationPage` with the `WebhooksNavigationOrder` constants; the `Webhooks.Replay` permission is registered but unused. Fuller rotation UX (revoke previous now) can extend `WebhookSecretManager` and the secret component. Runtime D10 (treat `!IsEnabledHere` as disabled) is not done; the UI already shows the state. Blocked notifications: user GUIDs in `OutgoingWebhookNotifyUserGuids` (JSON).
- Slice 4: use `WebhookEventTypes` and `WebhookCodeNameList.Parse` for the filter columns.
- Slice 5: `IncomingWebhookEndpoint.ROUTE_TEMPLATE`, `IpAllowlist.TryParse/Allows`; header `X-Api-Key` when `ApiKeyHeaderName` is empty; API keys verify against `ApiKeyHash` and `ApiKeyHashPrevious` while `ApiKeyPreviousExpiresWhen` is in the future.
