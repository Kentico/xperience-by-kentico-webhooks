import { expect, test } from "@playwright/test";
import { WebhooksAdminPage } from "../admin/webhooksAdminPage";
import { receiver } from "../shared/receiver";
import {
  allPayloads,
  createOutgoingWebhook,
  type OutgoingWebhookFixture,
  payloads,
  raiseCustomEvent,
  removeOutgoingWebhook,
  sleep,
  uniqueEventName,
} from "./outgoingWebhookSetup";

// Delivery pipeline: signing, retries, Blocked, strict order, and batching. Events are custom events raised through
// DancingGoat's sample endpoint, one unique event name per test, so tests do not see each other's deliveries.

test.describe("Outgoing delivery", () => {
  const fixtures: OutgoingWebhookFixture[] = [];

  test.afterEach(async ({ page }) => {
    for (const fixture of fixtures.splice(0)) {
      await removeOutgoingWebhook(page, fixture);
    }
  });

  test("sends a signed Standard Webhooks request", async ({ page }) => {
    const event = uniqueEventName("signed");
    const fixture = await createOutgoingWebhook(page, "signed", {
      customEvents: [event],
      batching: false,
    });
    fixtures.push(fixture);

    await raiseCustomEvent(event, { orderId: 42 });

    const [request] = await receiver.waitForRequests(fixture.endpoint);
    expect(request.signature).toMatchObject({ checked: true, valid: true });
    expect(request.webhookId).toMatch(/^msg_[0-9a-f]{32}$/);
    expect(request.headers["webhook-timestamp"]).toMatch(/^\d+$/);
    expect(request.headers["content-type"]).toContain("application/json");
    const [payload] = payloads(request);
    expect(payload.type).toBe(`custom.${event}`);
    expect(payload.data).toEqual({ orderId: 42 });
  });

  test("retries a failed delivery and logs each attempt", async ({ page }) => {
    const event = uniqueEventName("retry");
    const fixture = await createOutgoingWebhook(page, "retry", {
      customEvents: [event],
      batching: false,
      maxAttempts: 5,
    });
    fixtures.push(fixture);
    await receiver.putEndpoint(fixture.endpoint, {
      secret: fixture.secret,
      failNext: 2,
    });

    await raiseCustomEvent(event, { attempt: "retry" });

    // Backoff 5 s, then 10 s (±20 %)
    const requests = await receiver.waitForRequests(
      fixture.endpoint,
      (r) => r.some((x) => x.response.status === 200),
      60_000,
    );
    expect(requests.map((r) => r.response.status)).toEqual([500, 500, 200]);
    expect(new Set(requests.map((r) => r.webhookId)).size).toBe(1);
    expect(requests.every((r) => r.signature.valid === true)).toBe(true);

    // Call log tab: two failures and a success
    const admin = new WebhooksAdminPage(page);
    await admin.gotoTab(fixture.webhook, "Call log");
    const rows = page.getByRole("row").filter({ hasText: /Succeeded|Failed/ });
    await expect(rows).toHaveCount(3);
    await expect(rows.filter({ hasText: "Failed" })).toHaveCount(2);
    await expect(rows.filter({ hasText: "Succeeded" })).toHaveCount(1);
  });

  test("blocks the webhook after the last attempt and holds later events", async ({
    page,
  }) => {
    const event = uniqueEventName("blocked");
    const fixture = await createOutgoingWebhook(page, "blocked", {
      customEvents: [event],
      batching: false,
      maxAttempts: 2,
    });
    fixtures.push(fixture);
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
      await admin.gotoListing("outgoing");
      await expect(admin.listingRow(fixture.webhook.name)).toContainText(
        "Blocked",
        { timeout: 2_000 },
      );
    }).toPass({ timeout: 30_000 });

    // The receiver works again, but the webhook stays Blocked: a later event is held, not sent
    await receiver.putEndpoint(fixture.endpoint, { secret: fixture.secret });
    await receiver.clearRequests(fixture.endpoint);
    await raiseCustomEvent(event, { n: 2 });
    await sleep(8_000);
    expect(await receiver.requests(fixture.endpoint)).toHaveLength(0);
  });

  test("delivers quick events in order", async ({ page }) => {
    const event = uniqueEventName("order");
    const fixture = await createOutgoingWebhook(page, "order", {
      customEvents: [event],
      batching: false,
    });
    fixtures.push(fixture);

    for (let n = 1; n <= 6; n++) {
      await raiseCustomEvent(event, { n });
    }

    const requests = await receiver.waitForRequests(
      fixture.endpoint,
      (r) => allPayloads(r).length >= 6,
      60_000,
    );
    expect(allPayloads(requests).map((p) => p.data.n)).toEqual([
      1, 2, 3, 4, 5, 6,
    ]);
    // One request per event: batching is off
    expect(requests).toHaveLength(6);
  });

  test("sends ready events in batches", async ({ page }) => {
    const event = uniqueEventName("batch");
    const fixture = await createOutgoingWebhook(page, "batch", {
      customEvents: [event],
    });
    fixtures.push(fixture);
    // A slow receiver lets events pile up behind the first request
    await receiver.putEndpoint(fixture.endpoint, {
      secret: fixture.secret,
      delayMs: 3_000,
    });

    await raiseCustomEvent(event, { n: 1 });
    await sleep(1_500);
    for (let n = 2; n <= 5; n++) {
      await raiseCustomEvent(event, { n });
    }

    const requests = await receiver.waitForRequests(
      fixture.endpoint,
      (r) => allPayloads(r).length >= 5,
      60_000,
    );
    expect(allPayloads(requests).map((p) => p.data.n)).toEqual([1, 2, 3, 4, 5]);
    expect(requests.length).toBeLessThan(5);
    expect(requests.every((r) => r.signature.valid === true)).toBe(true);
    // Batch bodies are JSON arrays whose items carry their own message IDs
    const batch = requests.find((r) => r.bodyText?.startsWith("["));
    expect(batch).toBeDefined();
    expect(
      payloads(batch ?? requests[0]).every((p) => p.id?.startsWith("msg_")),
    ).toBe(true);
    // A batch's webhook-id is a hash of its members' IDs, as long as a single message ID
    expect(batch?.webhookId).toMatch(/^msg_[0-9a-f]{32}$/);
    expect(payloads(batch ?? requests[0]).map((p) => p.id)).not.toContain(
      batch?.webhookId,
    );
  });
});

test.describe("Sample transformer", () => {
  let fixture: OutgoingWebhookFixture | undefined;

  test.afterEach(async ({ page }) => {
    if (fixture) {
      await removeOutgoingWebhook(page, fixture);
    }
  });

  test("builds the body with the settings from the Settings tab", async ({
    page,
  }) => {
    const event = uniqueEventName("chat");
    fixture = await createOutgoingWebhook(page, "chat", {
      customEvents: [event],
      batching: false,
      transformer: "Chat message (sample) (dancinggoat.chat-message)",
    });
    const admin = new WebhooksAdminPage(page);
    await admin.gotoTab(fixture.webhook, "Settings");
    await admin.field("Channel").fill("#e2e-webhooks");
    await admin.save();
    await admin.expectMessage(/saved/i);

    await raiseCustomEvent(event, { displayName: "Order 7" });

    const [request] = await receiver.waitForRequests(fixture.endpoint);
    expect(request.signature.valid).toBe(true);
    expect(JSON.parse(request.bodyText ?? "{}")).toEqual({
      channel: "#e2e-webhooks",
      text: `custom.${event}: Order 7.`,
    });
  });
});
