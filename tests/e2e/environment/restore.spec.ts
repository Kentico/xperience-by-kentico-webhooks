import { expect, test, type Page } from "@playwright/test";
import {
  type CreatedWebhook,
  readCopyableValue,
  WebhooksAdminPage,
} from "../admin/webhooksAdminPage";
import { searchListing } from "../shared/adminListing";
import { adminBaseUrl } from "../shared/config";
import { hookUrl, receiver } from "../shared/receiver";
import {
  allPayloads,
  raiseCustomEvent,
  sleep,
} from "../outgoing/outgoingWebhookSetup";
import { OperationsPages } from "../operations/operationsPages";

// Disabled-on-restore (D10), in two phases around a DancingGoat restart (see README "Disabled-on-restore tests"):
//   1. prepare: in the default environment (Development), an enabled outgoing webhook delivers and an enabled
//      incoming webhook accepts a signed call.
//   2. verify: after a restart with another KenticoLabsWebhooks:EnvironmentName and SecretEncryptionKey (AppHost
//      Webhooks:EnvironmentName / Webhooks:SecretEncryptionKey), the same database looks like a restored copy: both
//      webhooks are disabled here, nothing is sent or accepted, the secrets can't be decrypted. Enabling and
//      regenerating the secret makes the outgoing webhook deliver again; the test then deletes everything.
// Each phase finds the webhooks by fixed names; the dashboard shows which environment DancingGoat runs in.

const DEFAULT_ENVIRONMENT = "Development";
const OUTGOING = {
  name: "E2E restore outgoing",
  codeName: "e2e_restore_outgoing",
};
const INCOMING = {
  name: "E2E restore incoming",
  codeName: "e2e_restore_incoming",
};
const EVENT = "e2e-restore";
const OUT_ENDPOINT = "e2e-restore-out";
// Receiver endpoint used only to keep the incoming webhook's secret between the phases
const IN_SECRET_ENDPOINT = "e2e-restore-in-secret";

async function currentEnvironment(page: Page): Promise<string> {
  await new OperationsPages(page).gotoDashboard();
  const text = await page
    .getByText(/Environment \S+/)
    .first()
    .innerText();
  return /Environment (\S+)/.exec(text)?.[1] ?? "";
}

async function findWebhook(
  page: Page,
  kind: "outgoing" | "incoming",
  name: string,
): Promise<CreatedWebhook | null> {
  const url = `${adminBaseUrl}/webhooks/${kind}`;
  await page.goto(url);
  const empty = page.getByText("There are no records to display");
  const search = page.getByRole("textbox", { name: "Search" });
  await expect(empty.or(search).first()).toBeVisible({ timeout: 30_000 });
  if (await empty.isVisible()) {
    return null;
  }
  await searchListing(page, url, name);
  const row = page.getByRole("row").filter({ hasText: name }).first();
  if (!(await row.isVisible().catch(() => false))) {
    return null;
  }
  await row.click();
  await expect(page).toHaveURL(/\/\d+\/general$/, { timeout: 30_000 });
  const id = Number(/\/(\d+)\/general$/.exec(page.url())?.[1]);
  return { kind, id, name, codeName: "" };
}

async function generateSecret(
  page: Page,
  webhook: CreatedWebhook,
  rotate: boolean,
): Promise<string> {
  const admin = new WebhooksAdminPage(page);
  await admin.gotoTab(webhook, "Authentication");
  const field = admin.secret();
  await (
    rotate
      ? field.root.getByRole("button", { name: /^Regenerate / })
      : field.generateButton
  ).click();
  await expect(field.value).toContainText("whsec_");
  return readCopyableValue(field.value);
}

async function endpointUrl(
  page: Page,
  webhook: CreatedWebhook,
): Promise<string> {
  await new WebhooksAdminPage(page).gotoTab(webhook, "General");
  const pattern = /https?:\/\/\S+\/webhooks\/in\/[0-9a-f-]{36}/i;
  const field = page.getByText(pattern).first();
  await expect(field).toBeVisible({ timeout: 30_000 });
  return pattern.exec(await readCopyableValue(field))?.[0] ?? "";
}

async function deleteIfFound(
  page: Page,
  kind: "outgoing" | "incoming",
  name: string,
): Promise<void> {
  const existing = await findWebhook(page, kind, name);
  if (existing) {
    await new WebhooksAdminPage(page).deleteFromListing(existing);
  }
}

async function requireWebhook(
  page: Page,
  kind: "outgoing" | "incoming",
  name: string,
): Promise<CreatedWebhook> {
  const webhook = await findWebhook(page, kind, name);
  if (!webhook) {
    throw new Error(
      `No ${kind} webhook '${name}': run the prepare phase first.`,
    );
  }
  return webhook;
}

// Which phase to run: E2E_RESTORE_PHASE=prepare, then verify after the restart. Unset: no tests (plain runs).
const phase = process.env.E2E_RESTORE_PHASE;

test.describe("Disabled on restore", () => {
  if (phase === "prepare") {
    test("prepare: webhooks work in the default environment", async ({
      page,
    }) => {
      expect(await currentEnvironment(page)).toBe(DEFAULT_ENVIRONMENT);
      const admin = new WebhooksAdminPage(page);

      // Start clean (an earlier prepare without a verify)
      await deleteIfFound(page, "outgoing", OUTGOING.name);
      await deleteIfFound(page, "incoming", INCOMING.name);

      const outgoing = await admin.create("outgoing", {
        ...OUTGOING,
        targetUrl: hookUrl(OUT_ENDPOINT),
      });
      const outSecret = await generateSecret(page, outgoing, false);
      await receiver.putEndpoint(OUT_ENDPOINT, { secret: outSecret });
      await receiver.clearRequests(OUT_ENDPOINT);
      await admin.gotoTab(outgoing, "Filters");
      await admin.field("CustomEventNames").fill(EVENT);
      await admin.save();
      await admin.expectMessage(/saved/i);
      await admin.gotoTab(outgoing, "General");
      await page.getByText("Enabled", { exact: true }).click();
      await admin.save();
      await admin.expectMessage(/saved/i);

      await raiseCustomEvent(EVENT, { phase: "prepare" });
      const [request] = await receiver.waitForRequests(OUT_ENDPOINT);
      expect(request.signature.valid).toBe(true);

      const incoming = await admin.create("incoming", INCOMING);
      const inSecret = await generateSecret(page, incoming, false);
      await receiver.putEndpoint(IN_SECRET_ENDPOINT, { secret: inSecret });
      const url = await endpointUrl(page, incoming);
      await admin.choose(
        "ProcessorCodeName",
        "Write to event log (kentico.log)",
      );
      await page.getByText("Enabled", { exact: true }).click();
      await admin.save();
      await admin.expectMessage(/saved/i);

      const sent = await receiver.send({
        url,
        secret: inSecret,
        payload: { phase: "prepare" },
      });
      expect(sent.status).toBe(202);
    });
  } else if (phase === "verify") {
    test("verify: restored webhooks are disabled here until enabled again", async ({
      page,
    }) => {
      expect(await currentEnvironment(page)).not.toBe(DEFAULT_ENVIRONMENT);
      const admin = new WebhooksAdminPage(page);
      const outgoing = await requireWebhook(page, "outgoing", OUTGOING.name);
      const incoming = await requireWebhook(page, "incoming", INCOMING.name);

      // Listings: "Disabled here" with the enable action; General tab callout
      await admin.gotoListingRow(outgoing);
      await expect(admin.listingRow(OUTGOING.name)).toContainText(
        "Disabled here",
      );
      await admin.gotoTab(outgoing, "General");
      await expect(
        page.getByText("Disabled in this environment"),
      ).toBeVisible();
      await expect(
        page.getByText("Regenerate the signing secret"),
      ).toBeVisible();

      // Nothing is sent or accepted
      await receiver.clearRequests(OUT_ENDPOINT);
      await raiseCustomEvent(EVENT, { phase: "verify-disabled" });
      await sleep(8_000);
      expect(await receiver.requests(OUT_ENDPOINT)).toHaveLength(0);

      const inSecret =
        (await receiver.getEndpoint(IN_SECRET_ENDPOINT))?.secret ?? "";
      const url = await endpointUrl(page, incoming);
      const rejected = await receiver.send({
        url,
        secret: inSecret,
        payload: { phase: "verify" },
      });
      expect(rejected.status).toBe(404);

      // Enable here from the listing, regenerate the undecryptable secret: delivers again
      await admin.gotoListingRow(outgoing);
      await admin
        .listingRow(OUTGOING.name)
        .getByTestId("button-EnableHere")
        .click();
      await admin.expectMessage(/enabled in this environment/i);
      await expect(admin.listingRow(OUTGOING.name)).toContainText("Active");
      const newSecret = await generateSecret(page, outgoing, true);
      await receiver.putEndpoint(OUT_ENDPOINT, { secret: newSecret });
      await receiver.clearRequests(OUT_ENDPOINT);
      await raiseCustomEvent(EVENT, { phase: "verify-enabled" });
      const requests = await receiver.waitForRequests(
        OUT_ENDPOINT,
        (r) => allPayloads(r).length > 0,
        60_000,
      );
      expect(requests.every((r) => r.signature.valid === true)).toBe(true);
      expect(allPayloads(requests).map((p) => p.data.phase)).toEqual([
        "verify-enabled",
      ]);

      // Clean up
      await admin.deleteFromListing(outgoing);
      await admin.deleteFromListing(incoming);
      await receiver.clearRequests(OUT_ENDPOINT);
      await receiver.deleteEndpoint(OUT_ENDPOINT);
      await receiver.deleteEndpoint(IN_SECRET_ENDPOINT);
    });
  }
});
