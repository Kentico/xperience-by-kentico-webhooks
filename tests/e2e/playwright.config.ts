import { defineConfig, devices } from "@playwright/test";
import {
  adminStorageStatePath,
  appBaseUrl,
  receiverBaseUrl,
  receiverServerCommand,
  webServerCommand,
  webServerTimeoutMs,
} from "./shared/config";

const isCi = !!process.env.CI;

// Projects named with --project (both "--project x" and "--project=x" forms)
function selectedProjects(): string[] {
  const args = process.argv;
  return args.flatMap((arg, index) => {
    if (arg.startsWith("--project=")) {
      return [arg.slice("--project=".length)];
    }
    if (arg === "--project" && index + 1 < args.length) {
      return [args[index + 1]];
    }
    return [];
  });
}

// The receiver project needs only the receiver, so it runs without DancingGoat or its database
const selected = selectedProjects();
const receiverOnly =
  selected.length > 0 && selected.every((project) => project === "receiver");

export default defineConfig({
  testDir: ".",
  testIgnore: ["node_modules/**"],
  // Sign-in can spend 60 seconds waiting for the admin shell, plus form and test steps.
  timeout: 3 * 60_000,
  fullyParallel: true,
  forbidOnly: isCi,
  retries: isCi ? 2 : 0,
  // Locally one worker: Xperience continuous integration stays on there, and its CI repository code deadlocks when a
  // content item is saved (its transaction holds a table lock on CI_FileMetadata and waits for the repository's
  // serialize.lock file) while another request holds serialize.lock and reads CI_FileMetadata (any CI-tracked object:
  // webhooks, roles, users). SQL Server can't see the cycle, so DancingGoat stops answering. The CI pipeline leaves
  // Xperience continuous integration off (Initialize-Database.ps1 -NoContinuousIntegration in
  // .github/workflows/ci.yml), so it runs 3 workers.
  // Pass --workers to override.
  workers: isCi ? 3 : 1,
  reporter: [["list"], ["html", { open: "never" }]],
  use: {
    baseURL: appBaseUrl,
    trace: "retain-on-failure",
    screenshot: "only-on-failure",
  },

  projects: [
    {
      name: "live-site",
      use: { ...devices["Desktop Chrome"] },
      testMatch: /[\\/]live-site[\\/].*\.spec\.ts/,
    },
    {
      name: "admin-setup",
      use: { ...devices["Desktop Chrome"] },
      testMatch: /[\\/]admin[\\/]auth\.setup\.ts/,
    },
    {
      name: "admin-tests",
      use: {
        ...devices["Desktop Chrome"],
        storageState: adminStorageStatePath,
      },
      testMatch: /[\\/]admin[\\/].*\.spec\.ts/,
      dependencies: ["admin-setup"],
    },
    {
      // Outgoing webhooks end to end: events in Xperience become signed requests to the receiver.
      // Run on both transports (see README "Outgoing webhook tests").
      name: "outgoing",
      use: {
        ...devices["Desktop Chrome"],
        storageState: adminStorageStatePath,
      },
      testMatch: /[\\/]outgoing[\\/].*\.spec\.ts/,
      dependencies: ["admin-setup"],
    },
    {
      // Incoming webhooks end to end: the receiver signs and posts calls to DancingGoat's endpoint.
      // Run on both transports (see README "Webhook tests on both transports").
      name: "incoming",
      use: {
        ...devices["Desktop Chrome"],
        storageState: adminStorageStatePath,
      },
      testMatch: /[\\/]incoming[\\/].*\.spec\.ts/,
      dependencies: ["admin-setup"],
    },
    {
      // Operations: call log detail, replay and skip, test console, dashboard, secret rotation, Blocked notification.
      // Run on both transports.
      name: "operations",
      use: {
        ...devices["Desktop Chrome"],
        storageState: adminStorageStatePath,
      },
      testMatch: /[\\/]operations[\\/].*\.spec\.ts/,
      dependencies: ["admin-setup"],
    },
    {
      // Disabled-on-restore (D10): two phases around a DancingGoat restart with another webhooks environment name.
      // Its tests exist only when E2E_RESTORE_PHASE is set (prepare or verify), so plain runs skip it. See README
      // "Disabled-on-restore tests".
      name: "environment",
      use: {
        ...devices["Desktop Chrome"],
        storageState: adminStorageStatePath,
      },
      testMatch: /[\\/]environment[\\/].*\.spec\.ts/,
      dependencies: ["admin-setup"],
    },
    {
      // External system simulator checks over HTTP; no browser
      name: "receiver",
      testMatch: /[\\/]receiver[\\/].*\.spec\.ts/,
    },
  ],

  webServer: [
    // Starts DancingGoat unless it is already running (locally). Readiness uses
    // /admin because the live site returns 500 until a license is installed.
    ...(receiverOnly
      ? []
      : [
          {
            command: webServerCommand,
            url: `${appBaseUrl}/admin`,
            timeout: webServerTimeoutMs,
            reuseExistingServer: !isCi,
            stdout: "pipe" as const,
          },
        ]),
    // The webhook receiver (examples/WebhookReceiver), unless it is already running
    {
      command: receiverServerCommand,
      url: `${receiverBaseUrl}/health`,
      timeout: webServerTimeoutMs,
      reuseExistingServer: !isCi,
      // Its own URL: CI sets ASPNETCORE_URLS for DancingGoat, which the receiver would inherit
      env: { ASPNETCORE_URLS: receiverBaseUrl },
    },
  ],
});
