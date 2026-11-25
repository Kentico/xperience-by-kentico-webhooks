import fs from "node:fs";
import path from "node:path";

// Centralized test configuration. Every value has a local default and an
// environment variable override (used by CI and the Aspire AppHost).

const dancingGoatPath = path.resolve(
  __dirname,
  "../../../examples/DancingGoat",
);

const webhookReceiverPath = path.resolve(
  __dirname,
  "../../../examples/WebhookReceiver",
);

// Default: a project's launch profile URL, so the randomized DancingGoat port set by
// repository setup (and the receiver's fixed port) is not duplicated here.
function launchProfileUrl(projectPath: string, profile: string): string {
  const launchSettings = JSON.parse(
    fs.readFileSync(
      path.join(projectPath, "Properties/launchSettings.json"),
      "utf8",
    ),
  ) as { profiles: Partial<Record<string, { applicationUrl: string }>> };
  const url = launchSettings.profiles[profile]?.applicationUrl;
  if (!url) {
    throw new Error(
      `No applicationUrl in the ${profile} profile of ${projectPath}/Properties/launchSettings.json`,
    );
  }
  return url.split(";")[0];
}

export const appBaseUrl = (
  process.env.DANCING_GOAT_BASE_URL ??
  launchProfileUrl(dancingGoatPath, "DancingGoat")
).replace(/\/$/, "");

// External system simulator (examples/WebhookReceiver): records outgoing webhooks
// and sends signed incoming ones. Tests talk to it with shared/receiver.ts.
export const receiverBaseUrl = (
  process.env.WEBHOOK_RECEIVER_URL ??
  launchProfileUrl(webhookReceiverPath, "WebhookReceiver")
).replace(/\/$/, "");

// --no-launch-profile: the URL comes from ASPNETCORE_URLS, set by playwright.config.ts
export const receiverServerCommand =
  process.env.E2E_RECEIVER_COMMAND ??
  `dotnet run --project "${webhookReceiverPath}" --no-launch-profile`;

export const adminBaseUrl = process.env.ADMIN_BASE_URL ?? `${appBaseUrl}/admin`;

// The repository's "administrator" account: its password hash is committed in the CI repository
// (examples/DancingGoat/App_Data/CIRepository/@global/cms.user), which every database restores.
export const adminUsername = "administrator";
export const adminPassword = "Pass@12345";

// Storage state written by the `admin-setup` project (admin/auth.setup.ts) and
// reused by `admin-tests`, so admin specs start signed in.
export const adminStorageStatePath = path.resolve(
  __dirname,
  "../playwright/.auth/admin.json",
);

export const webServerCommand =
  process.env.E2E_WEB_SERVER_COMMAND ??
  `dotnet run --project "${dancingGoatPath}"`;

export const webServerTimeoutMs = Number.parseInt(
  process.env.E2E_WEB_SERVER_TIMEOUT_MS ?? "180000",
  10,
);
