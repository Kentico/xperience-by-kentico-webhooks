# Slice 3b – Generated Info classes (Xperience code generator)

User request (2026-11-24): generate the object type classes with Xperience's built-in code generator instead of `.agent-resources/webhooks/gen-infos.ps1`. Runs after slice 3, before slice 4. Read `PLAN.md` (D4, D14), the `## API summary` in `implementation-spec-1.md`, and the `## UI summary` in `implementation-spec-3.md` (columns slice 3 added).

## Docs (kentico-docs-mcp)

- "Generate code files for system objects" (`--kxp-codegen`, `--type Classes`, `--include`, `--location`, `--namespace`, `--with-provider-class`, `--skip-confirmation`).
- "Object types" → "Configure code generation for object types" (the class's Code tab settings: ID/GUID/code name/display name/last modified columns, which the generator reads from the class definition).
- "Object type configuration" → "Configure object types in a partial class" (customizations in a separate partial file with a static constructor; never edit `*.generated.cs`).

## Ownership

- `src/Kentico.Xperience.Labs.Webhooks.Admin/Data/**` (Info classes, installer), tests that touch them, `.agent-resources/webhooks/gen-infos.ps1` (delete), `docs/Contributing-Setup.md` (how to add a column and regenerate).
- No other behavior changes.

## Contents

1. **Installer owns code generation settings.** The installer must set each class's code generation settings (the Code tab: ID, GUID, code name, display name, last-modified columns; object type name; whatever else the generator reads) in the class definition so regeneration is reproducible from any database the installer has run on. Keep the installer idempotent (no re-save when nothing changed; field GUIDs stay stable).
2. **Generate** from DancingGoat with the database current (installer has run): `dotnet run --no-build --project examples/DancingGoat -- --kxp-codegen --type Classes --include "kenticolabswebhooks.*" --location "<path to src/.../Data/{name}>" --namespace "Kentico.Xperience.Labs.Webhooks.Admin.Data" (or the namespace the code uses today) --with-provider-class False --skip-confirmation`. Stop DancingGoat/Aspire first if they lock the build. Check the exact parameter names and `--location` macros in the docs.
3. **Replace hand-written Info classes** with the generated `*.generated.cs` files. Move everything the generator does not produce (CI/CD settings, `SerializationSettings.ExcludedFieldNames`, `ContinuousIntegrationSettings`, `LogEvents`/`SupportsCloning`/other `TYPEINFO` tweaks, enum helpers, constants other code uses) into partial classes in separate files (e.g. `IncomingWebhookInfo.cs`) per the docs' partial-class pattern. Keep public type names, `OBJECT_TYPE` constants, property names and types stable so slice 1–3 code compiles unchanged; where the generator's types differ (e.g. `Guid` vs `string`, nullable), adapt the callers minimally and note it.
4. **Delete `gen-infos.ps1`** and any references to it. Add a short "Add a column to a webhook class" section to `docs/Contributing-Setup.md`: change the installer, run the site once, run the codegen command (give it verbatim), commit the generated files and CIRepository class XML together. Consider a small `scripts/Generate-WebhookClasses.ps1` wrapper if the command is long; keep it in the repo's script style.
5. **Module name vs. code generation** (open check in STATUS). Read the user-provided reference: https://github.com/Kentico/xperience-by-kentico-lucene/blob/seangwright-lucene-admin-index-ui/docs/Managing-Indexes.md#module-classes-in-the-administration (also on disk: `git -C ..\xperience-by-kentico-lucene show origin/seangwright-lucene-admin-index-ui:docs/Managing-Indexes.md`). Lucene names its module `CMS.Integration.Lucene`: the `CMS` prefix stops consumer sites' code generator from producing duplicates of the Info classes the package ships, and makes Xperience treat it as a default system module (settings read-only, Classes tab hides its `Other` classes outside development mode). The user expects this to complicate generating our own classes. Work out, by trying it against the local database:
   - whether `--kxp-codegen --type Classes --include "kenticolabswebhooks.*"` still generates classes whose module code name starts with `CMS.` (and with CMSDevelopmentMode / development mode on, if that matters);
   - if not, a reliable maintainer workflow that still uses the built-in generator (e.g. a script that generates against a non-`CMS.` module name in a scratch step, or a documented development-mode switch) without leaving consumers exposed to duplicate classes;
   - the module rename itself: change the installer to a `CMS.`-prefixed code name (proposal: `CMS.Integration.Labs.Webhooks`, display name "Kentico Labs - Webhooks"), keep class code names `kenticolabswebhooks.*` and table names unchanged, and make the installer migrate an existing `Kentico.Xperience.Labs.Webhooks` resource (rename or reassign classes) so the local database and the committed CIRepository move over cleanly.
   **User guidance (2026-11-24):** running DancingGoat locally in Xperience development mode should let the generator produce the `CMS.`-prefixed module's classes. Start there: development mode is the boolean appsettings key `CMSDevelopmentMode` (confirmed by the user); set it to `true` for local DancingGoat only (`appsettings.Development.json` or an env var set by the generator script — never in `appsettings.json`/CI/production config; record it in `dancinggoat-overlay.md` if DancingGoat changes), and generate. Output directory: this repository's library project, `src/Kentico.Xperience.Labs.Webhooks.Admin` (e.g. its `Data/` folder), not DancingGoat.
   Record the outcome in the Codegen summary and in `docs/Contributing-Setup.md`. If the `CMS.` prefix makes the built-in generator unusable with no clean workaround, stop and report that in your summary with the options, rather than falling back to a hand-written generator script.

## Done when

- `dotnet build Kentico.Xperience.Labs.Webhooks.slnx`, `dotnet test tests/Kentico.Xperience.Labs.Webhooks.Tests`, `dotnet format --no-restore` pass.
- Running the generator a second time produces no diff (`git status` clean for the generated files).
- DancingGoat starts, installer makes no changes on restart (CIRepository class files unchanged unless the code generation settings were added – then exactly once), and the admin Playwright project from slice 3 still passes (`aspire run`, then `npx playwright test --project=admin-tests` in `tests/e2e`). Stop what you start.
- Append `## Codegen summary` to this file: command used, files generated, partial-class contents, caller changes, result of the module-name check. Do not commit.

## Codegen summary

Done 2026-11-24.

### Module name check (result)

- Generator source (Kentico.Web.Mvc `CodeGenerator`, 31.10.3): `--type Classes` drops classes whose module name starts with `CMS` (`ResourceInfoUtils.IsSystemName`, case-insensitive) unless `SystemContext.DevelopmentMode` is on. Tried against the local database: after the rename, the plain command reports success and writes nothing; with `CMSDevelopmentMode=true` (environment variable) it writes all six classes.
- Catch: in development mode the templates write `public class` instead of `public partial class` (`InfoTemplate.GeneratePartialClass => !SystemContext.DevelopmentMode`, made for Kentico's own non-partial system classes). Partial-class customizations then do not compile.
- Workflow chosen: `scripts/Generate-WebhookClasses.ps1` sets `CMSDevelopmentMode=true` for the generator process only (never in appsettings, CI, or production; DancingGoat unchanged, no overlay entry), generates into a temp folder, checks for exactly the six expected files, each with one `public class <Name>Info : AbstractInfo<` line, inserts `partial`, converts CRLF to LF, and copies them into `Data/`. Nothing else in the generated output changes; no hand-written generator.
- Rejected alternatives: non-partial classes with TYPEINFO tweaks applied from module init (timing risk, unit tests see unconfigured TYPEINFO, more caller churn); renaming the module temporarily during generation (the installer renames it back at startup and CI writes the resource file); `CMSDevelopmentMode` in `appsettings.Development.json` (whole local admin in development mode, still non-partial).

### Command

`./scripts/Generate-WebhookClasses.ps1` (or `-NoBuild`). It runs
`dotnet run --no-build --project examples/DancingGoat -- --kxp-codegen --type Classes --include "kenticolabswebhooks.*" --location <temp> --skip-confirmation` with `$env:CMSDevelopmentMode = 'true'`. No `--namespace`: each class's code generation settings carry it. The installer runs at the same startup, before generation, so a column added to `WebhooksClassColumns.cs` reaches the database and the generated class in one run.

### Files

- Generated (`src/Kentico.Xperience.Labs.Webhooks.Admin/Data/`): `IncomingWebhookInfo.generated.cs`, `OutgoingWebhookInfo.generated.cs`, `DeliveryInfo.generated.cs`, `CallLogInfo.generated.cs`, `ChangeHistoryInfo.generated.cs`, `QueueMessageInfo.generated.cs`.
- Partial classes: `IncomingWebhookInfo.cs`, `OutgoingWebhookInfo.cs` (rewritten), `DeliveryInfo.cs`, `CallLogInfo.cs`, `ChangeHistoryInfo.cs`, `QueueMessageInfo.cs` (new).
- Column list: `WebhooksClassColumns.cs`, hand-maintained, one description per column (was `WebhooksClassColumns.generated.cs` from gen-infos).
- Removed: `.agent-resources/webhooks/gen-infos.ps1`, `Data/WebhooksClassColumns.generated.cs`, `Data/Webhook{Delivery,CallLog,ChangeHistory,QueueMessage}Info.generated.cs`.
- New: `scripts/Generate-WebhookClasses.ps1`. Docs: `docs/Contributing-Setup.md` "Webhook classes and generated Info classes" and "Add a column to a webhook class". `implementation-spec-1.md` API summary lines on type names, module name, and adding columns point to the new state.

### Partial-class contents

- All six: `CLASS_NAME` constant (the generator emits none) and a static constructor that adjusts `TYPEINFO` (runs after the generated field initializer).
- Incoming/Outgoing: `SensitiveColumns = SecretColumns`, `ContinuousIntegrationSettings.Enabled = true`, `SerializationSettings.ExcludedFieldNames` += new internal `SerializationExcludedColumns` (secrets, runtime state, enabled environment, user IDs: same sets as before); `SecretColumns`, `RuntimeStateColumns` unchanged.
- Delivery/CallLog/ChangeHistory/QueueMessage: `TouchCacheDependencies = false`, `SupportsCloning = false`, `LogEvents = false` (the generator always emits `TouchCacheDependencies = true`).

### Installer changes

- Module code name `CMS.Integration.Labs.Webhooks` (display name "Kentico Labs - Webhooks", same GUID). Migration: finds the new name, else the legacy `Kentico.Xperience.Labs.Webhooks`, and renames that resource in place; IDs and class assignments stay.
- Each class gets `ClassCodeGenerationSettings` (namespace `Kentico.Xperience.Labs.Webhooks.Admin.Data`, object type, GUID / code name / display name / last-modified columns, hashtables ID+Name+GUID only for the two webhook types) from `BuildCodeGenerationSettings` and a new `CodeGenerationColumns` record on `ClassDefinition` (`Classes` now internal). Explicit settings stop the generator's guesses (with empty settings it took `IncomingWebhookName` as the code name column and `QueueMessagePopReceipt` as the GUID column).
- Each field gets `fielddescription` = `WebhookColumn.Description` (new record member); the generator writes it as the property doc comment.
- Class and table names, field GUIDs, indexes unchanged. Idempotent: later starts save nothing.

### Caller changes

- Type renames forced by the generator (Info name = class code name after the dot): `WebhookDeliveryInfo` → `DeliveryInfo`, `WebhookCallLogInfo` → `CallLogInfo`, `WebhookChangeHistoryInfo` → `ChangeHistoryInfo`, `WebhookQueueMessageInfo` → `QueueMessageInfo`. Updated in `Data/WebhookColumnDefaults.cs`, `Data/WebhooksModuleInstaller.cs`, `ChangeHistory/WebhookChangeHistoryRecorder.cs`, `UIPages/Shared/WebhookHistoryListingPages.cs`, tests. Keeping the old names would mean renaming the classes (object types, tables), which this slice excludes.
- Property names and types unchanged. Behavior change: generated getters return the column's database default for NULL (e.g. `IncomingWebhookProcessingMode` → `"Queued"`, `OutgoingWebhookNextSequenceNumber` → `1`) instead of empty / 0. Generated files use block-scoped namespaces; `dotnet format` skips `*.generated.cs`.

### CIRepository

- `@global/cms.resource/kentico.xperience.labs.webhooks.xml` deleted by CI, `@global/cms.resource/cms.integration.labs.webhooks.xml` written (CMS-prefixed resources are serialized).
- Six `@global/cms.class/kenticolabswebhooks.*.xml` rewritten once: `ClassCodeGenerationSettings`, `fielddescription` per field, `ClassResourceID` code name `CMS.Integration.Labs.Webhooks`. Unchanged by later starts, generator runs, and the e2e run.
- Fresh database: scratch database (dbmanager) + `--kxp-ci-restore` → exit 0, one resource `CMS.Integration.Labs.Webhooks` with the fixed GUID, six classes on it. Scratch database dropped.

### Verified

- `dotnet build Kentico.Xperience.Labs.Webhooks.slnx`: 0 errors, only the existing NU1902/NU1903 Pkcs warnings.
- `dotnet test tests/Kentico.Xperience.Labs.Webhooks.Tests`: 210 passed (new: code generation settings match generated TYPEINFO; partial classes configure TYPEINFO; column descriptions fit doc comments. `LogEvents` not asserted: its getter needs the service container).
- `dotnet format --no-restore`, then `--verify-no-changes`: clean; generated files untouched.
- Second `./scripts/Generate-WebhookClasses.ps1` (with build): six generated files byte-identical (MD5), CIRepository files byte-identical, temp folder removed. (All files are untracked, so `git status` cannot show this yet.)
- `aspire run`: dancinggoat and webhook-receiver healthy, no class updates logged; `npx playwright test --project=admin-tests` in `tests/e2e`: 9 passed. Aspire stopped.

### Open

- STATUS open check "Module code name ... not `CMS.`-prefixed" is resolved here; STATUS not updated by this slice.
- Existing installs rename the module on first start; their CI repositories show the resource file rename and class file changes once.
