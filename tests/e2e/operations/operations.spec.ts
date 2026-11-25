import { expect, test, type Page } from "@playwright/test";
import {
  readCopyableValue,
  WebhooksAdminPage,
} from "../admin/webhooksAdminPage";
import {
  createIncomingWebhook,
  type IncomingWebhookFixture,
  removeIncomingWebhook,
} from "../incoming/incomingWebhookSetup";
import { waitForEmailHtml } from "../shared/mailpit";
import { receiver } from "../shared/receiver";
import {
  allPayloads,
  createOutgoingWebhook,
  type OutgoingWebhookFixture,
  raiseCustomEvent,
  removeOutgoingWebhook,
  uniqueEventName,
} from "../outgoing/outgoingWebhookSetup";
import { OperationsPages } from "./operationsPages";

// Operations (slice 6): replay and skip of the delivery that blocked a webhook, the call log detail, the test console,
// the dashboard, secret rotation, and the "Webhook blocked" notification. Custom events are raised through
// DancingGoat's sample endpoint; each test uses its own event name and receiver endpoint.

const ADMIN_EMAIL = "administrator@localhost.local";
const TARGET_TOKEN = "e2e-target-token-do-not-log";

// A webhook with 2 attempts per delivery whose receiver keeps failing until the test fixes it.
async function blockedWebhook(
  page: Page,
  prefix: string,
  event: string,
): Promise<OutgoingWebhookFixture> {
  const fixture = await createOutgoingWebhook(page, prefix, {
    customEvents: [event],
    batching: false,
    maxAttempts: 2,
  });
  await receiver.putEndpoint(fixture.endpoint, {
    secret: fixture.secret,
    failNext: 100,
  });
  await raiseCustomEvent(event, { n: 1 });
  await receiver.waitForRequests(
    fixture.endpoint,
    (r) => r.length >= 2,
    60_000,
  );

  const admin = new WebhooksAdminPage(page);
  await expect(async () => {
    await admin.gotoListingRow(fixture.webhook);
    await expect(admin.listingRow(fixture.webhook.name)).toContainText(
      "Blocked",
      { timeout: 2_000 },
    );
  }).toPass({ timeout: 30_000 });

  // A later event is held behind the blocking delivery
  await raiseCustomEvent(event, { n: 2 });
  return fixture;
}

test.describe("Operations", () => {
  const outgoing: OutgoingWebhookFixture[] = [];
  const incoming: IncomingWebhookFixture[] = [];

  test.afterEach(async ({ page }) => {
    for (const fixture of outgoing.splice(0)) {
      await removeOutgoingWebhook(page, fixture);
    }
    for (const fixture of incoming.splice(0)) {
      await removeIncomingWebhook(page, fixture);
    }
  });

  test("replaying the blocking delivery unblocks the webhook; the call detail redacts credentials", async ({
    page,
  }) => {
    const event = uniqueEventName("replay");
    const fixture = await createOutgoingWebhook(page, "replay", {
      customEvents: [event],
      batching: false,
      maxAttempts: 2,
    });
    outgoing.push(fixture);

    // Bearer credential for the target: the call log must never show it
    const admin = new WebhooksAdminPage(page);
    await admin.gotoTab(fixture.webhook, "Authentication");
    await admin.choose("TargetAuthType", "Bearer token (Authorization header)");
    await admin.field("TargetCredential").fill(TARGET_TOKEN);
    await admin.save();
    await admin.expectMessage(/saved/i);

    await receiver.putEndpoint(fixture.endpoint, {
      secret: fixture.secret,
      failNext: 100,
    });
    await raiseCustomEvent(event, { n: 1 });
    await receiver.waitForRequests(
      fixture.endpoint,
      (r) => r.length >= 2,
      60_000,
    );
    const ops = new OperationsPages(page);
    await expect(async () => {
      await admin.gotoListingRow(fixture.webhook);
      await expect(admin.listingRow(fixture.webhook.name)).toContainText(
        "Blocked",
        { timeout: 2_000 },
      );
    }).toPass({ timeout: 30_000 });
    await raiseCustomEvent(event, { n: 2 });

    // Call detail of the failed attempt: redacted headers, no token, no secret
    await ops.openCall(fixture.webhook, "Failed");
    const detail = page.getByTestId("call-log-detail");
    await expect(detail).toContainText("This delivery blocks the webhook");
    const headers = page.getByTestId("call-log-request-headers");
    await expect(
      headers.getByRole("row").filter({ hasText: /^authorization/i }),
    ).toContainText("[redacted]");
    await expect(
      headers.getByRole("row").filter({ hasText: /^webhook-signature/i }),
    ).toContainText("[redacted]");
    await expect(
      headers.getByRole("row").filter({ hasText: /^webhook-id/i }),
    ).toContainText("msg_");
    await expect(detail).not.toContainText(TARGET_TOKEN);
    await expect(detail).not.toContainText(fixture.secret);
    await expect(page.getByTestId("call-log-response-body")).toBeVisible();

    // The receiver works again; replay sends the blocked delivery, then the held one, in order
    await receiver.putEndpoint(fixture.endpoint, { secret: fixture.secret });
    await receiver.clearRequests(fixture.endpoint);
    await ops.detailButton("Replay delivery").click();
    await admin.expectMessage(/queued again and the webhook is active/i);

    const requests = await receiver.waitForRequests(
      fixture.endpoint,
      (r) => allPayloads(r).length >= 2,
      60_000,
    );
    expect(allPayloads(requests).map((p) => p.data.n)).toEqual([1, 2]);
    expect(requests[0].headers.authorization).toBe(`Bearer ${TARGET_TOKEN}`);
    await admin.gotoListingRow(fixture.webhook);
    await expect(admin.listingRow(fixture.webhook.name)).toContainText(
      "Active",
    );
  });

  test("skipping the blocking delivery unblocks the webhook and sends the held events", async ({
    page,
  }) => {
    const event = uniqueEventName("skip");
    const fixture = await blockedWebhook(page, "skip", event);
    outgoing.push(fixture);

    await receiver.putEndpoint(fixture.endpoint, { secret: fixture.secret });
    await receiver.clearRequests(fixture.endpoint);
    const ops = new OperationsPages(page);
    await ops.openCall(fixture.webhook, "Failed");
    await ops.detailButton("Skip delivery").click();
    await new WebhooksAdminPage(page).expectMessage(
      /skipped and the webhook is active/i,
    );

    const requests = await receiver.waitForRequests(
      fixture.endpoint,
      (r) => allPayloads(r).length >= 1,
      60_000,
    );
    expect(allPayloads(requests).map((p) => p.data.n)).toEqual([2]);
  });

  test("sends a 'Webhook blocked' notification email to the selected users", async ({
    page,
  }) => {
    const event = uniqueEventName("notify");
    const fixture = await createOutgoingWebhook(page, "notify", {
      customEvents: [event],
      batching: false,
      maxAttempts: 2,
    });
    outgoing.push(fixture);
    const admin = new WebhooksAdminPage(page);
    await admin.gotoTab(fixture.webhook, "Notifications");
    await page.getByTestId("notify-when-blocked").click();
    await page
      .getByText(/(^administrator$)|(\(administrator\)$)/)
      .last()
      .click();
    await page.keyboard.press("Escape");
    await admin.save();
    await admin.expectMessage(/saved/i);

    await receiver.putEndpoint(fixture.endpoint, {
      secret: fixture.secret,
      failNext: 100,
    });
    await raiseCustomEvent(event, { n: 1 });

    const html = await waitForEmailHtml(
      ADMIN_EMAIL,
      90_000,
      fixture.webhook.name,
    );
    expect(html).toContain(fixture.webhook.name);
    expect(html).toMatch(/\/admin\/webhooks\/call-log\/\d+/);
  });

  test("the test console sends a ping that reaches the receiver", async ({
    page,
  }) => {
    const fixture = await createOutgoingWebhook(page, "console", {
      customEvents: [uniqueEventName("console")],
      batching: false,
    });
    outgoing.push(fixture);

    const ops = new OperationsPages(page);
    await ops.gotoTestConsole();
    await ops.chooseInSelect(
      "test-console-outgoing-webhook",
      fixture.webhook.name,
    );
    await page.getByRole("button", { name: "Send", exact: true }).click();

    const result = page.getByTestId("test-console-send-result");
    await expect(result).toContainText("Succeeded", { timeout: 30_000 });
    await expect(result).toContainText("200");
    const [request] = await receiver.waitForRequests(fixture.endpoint);
    expect(request.signature).toMatchObject({ checked: true, valid: true });
    expect(JSON.parse(request.bodyText ?? "{}")).toMatchObject({
      type: "webhook.ping",
      test: true,
    });
    // The console shows the saved call log row: the signature is redacted
    await expect(
      page.getByTestId("test-console-request-headers"),
    ).toContainText("webhook-signature: [redacted]");

    // The dashboard counts the call for this webhook
    await ops.gotoDashboard();
    await expect(page.getByTestId("webhooks-dashboard-kpis")).toContainText(
      "Calls",
    );
    await expect(
      page.getByTestId("webhooks-dashboard-by-webhook"),
    ).toContainText(fixture.webhook.name);
    await expect(
      page.getByTestId("webhooks-dashboard-transport"),
    ).toContainText(/AzureStorageQueue|Database/);
  });

  test("the test console shows a signature that the incoming endpoint accepts", async ({
    page,
  }) => {
    const fixture = await createIncomingWebhook(page, "console-in", {
      processor: "Write to event log (kentico.log)",
    });
    incoming.push(fixture);

    const ops = new OperationsPages(page);
    await ops.gotoTestConsole();
    await ops.chooseInSelect(
      "test-console-incoming-webhook",
      fixture.webhook.name,
    );
    await page.getByLabel("Signing secret (optional)").fill(fixture.secret);
    await page.getByRole("button", { name: "Show request" }).click();

    const preview = page.getByTestId("test-console-preview");
    await expect(preview).toBeVisible({ timeout: 30_000 });
    const curl = await page.getByTestId("test-console-curl").innerText();
    expect(curl).not.toContain(fixture.secret);
    const signature = await readCopyableValue(
      page.getByTestId("test-console-signature"),
    );
    const header = (name: string) =>
      new RegExp(`-H '${name}: ([^']+)'`).exec(curl)?.[1] ?? "";
    const body = /--data-raw '([^']*)'/.exec(curl)?.[1] ?? "";

    const response = await fetch(fixture.url, {
      method: "POST",
      headers: {
        "Content-Type": "application/json",
        "webhook-id": header("webhook-id"),
        "webhook-timestamp": header("webhook-timestamp"),
        "webhook-signature": signature,
      },
      body,
    });
    expect(response.status, await response.text()).toBe(202);
  });

  test("rotation: old and new signing secrets both verify until the previous one is revoked", async ({
    page,
  }) => {
    const event = uniqueEventName("rotate");
    const fixture = await createOutgoingWebhook(page, "rotate", {
      customEvents: [event],
      batching: false,
    });
    outgoing.push(fixture);
    const oldSecret = fixture.secret;

    const admin = new WebhooksAdminPage(page);
    await admin.gotoTab(fixture.webhook, "Authentication");
    const secretField = admin.secret();
    await secretField.rotateButton.click();
    await secretField.confirmRotateButton.click();
    await expect(secretField.value).toContainText("whsec_");
    const newSecret = await readCopyableValue(secretField.value);
    expect(newSecret).not.toBe(oldSecret);
    await expect(page.getByTestId("webhook-secret-previous")).toContainText(
      "expires at",
    );

    // During the window the request carries both signatures: either secret verifies
    for (const [n, secret] of [
      [1, oldSecret],
      [2, newSecret],
    ] as const) {
      await receiver.putEndpoint(fixture.endpoint, { secret });
      await raiseCustomEvent(event, { n });
      const requests = await receiver.waitForRequests(
        fixture.endpoint,
        (r) => allPayloads(r).some((p) => p.data.n === n),
        60_000,
      );
      const request = requests.find((r) =>
        allPayloads([r]).some((p) => p.data.n === n),
      );
      expect(request?.signature.valid).toBe(true);
      expect(request?.headers["webhook-signature"].split(" ")).toHaveLength(2);
    }

    // Revoke the previous secret: only the new one verifies
    await page.reload();
    await page.getByRole("button", { name: "Revoke previous now" }).click();
    await page.getByRole("button", { name: "Revoke", exact: true }).click();
    await admin.expectMessage(/no longer works/i);
    await expect(page.getByTestId("webhook-secret-previous")).toHaveCount(0);

    await receiver.putEndpoint(fixture.endpoint, { secret: oldSecret });
    await receiver.clearRequests(fixture.endpoint);
    await raiseCustomEvent(event, { n: 3 });
    const [request] = await receiver.waitForRequests(fixture.endpoint);
    expect(request.signature.valid).toBe(false);
    expect(request.headers["webhook-signature"].split(" ")).toHaveLength(1);
  });
});
