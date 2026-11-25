import { expect, test, type Page } from "@playwright/test";
import { WebhooksAdminPage } from "../admin/webhooksAdminPage";
import { newSecret, receiver } from "../shared/receiver";
import {
  ContactsAdminPage,
  createIncomingWebhook,
  type IncomingWebhookFixture,
  removeIncomingWebhook,
  sendTo,
  uniqueEmail,
} from "./incomingWebhookSetup";

// Incoming webhooks: the receiver (examples/WebhookReceiver) posts signed calls to DancingGoat's endpoint, where the
// sample processor dancinggoat.contact-upsert creates contacts. Run on both transports (README).

const logProcessor = "Write to event log (kentico.log)";

let fixtures: IncomingWebhookFixture[] = [];
let emails: string[] = [];

test.afterEach(async ({ page }) => {
  for (const fixture of fixtures) {
    await removeIncomingWebhook(page, fixture);
  }
  fixtures = [];
  const contacts = new ContactsAdminPage(page);
  for (const email of emails) {
    await contacts.deleteIfExists(email);
  }
  emails = [];
});

async function setUp(
  page: Page,
  prefix: string,
  setup: Parameters<typeof createIncomingWebhook>[2] = {},
): Promise<IncomingWebhookFixture> {
  const fixture = await createIncomingWebhook(page, prefix, setup);
  fixtures.push(fixture);
  return fixture;
}

function email(prefix: string): string {
  const value = uniqueEmail(prefix);
  emails.push(value);
  return value;
}

// Rows of the webhook's Call log tab with a status
async function callLogRows(
  page: Page,
  fixture: IncomingWebhookFixture,
  status: string,
) {
  const admin = new WebhooksAdminPage(page);
  await admin.gotoTab(fixture.webhook, "Call log");
  // The call log listing has no row actions; wait for its columns (the rows follow, counts retry)
  await expect(
    page.getByRole("columnheader", { name: "Message ID" }),
  ).toBeVisible({ timeout: 30_000 });
  return page
    .getByRole("row")
    .filter({ has: page.getByRole("cell", { name: status, exact: true }) });
}

test.describe("Incoming webhooks", () => {
  test("a signed call is queued (202) and the processor creates the contact", async ({
    page,
  }) => {
    const fixture = await setUp(page, "queued");
    const address = email("queued");

    const result = await sendTo(fixture, {
      payload: { email: address, firstName: "Queued", lastName: "Sender" },
    });

    expect(result.status, result.body).toBe(202);
    expect(result.headers["cache-control"]).toBe("no-store");
    expect(JSON.parse(result.body)).toEqual({ messageId: result.messageId });
    await new ContactsAdminPage(page).expectContact(address, "Queued");
  });

  test("an inline call returns the processor result", async ({ page }) => {
    const fixture = await setUp(page, "inline", { inline: true });
    const address = email("inline");

    const first = await sendTo(fixture, {
      payload: { email: address, firstName: "Inline" },
    });
    expect(first.status, first.body).toBe(200);
    expect(JSON.parse(first.body)).toMatchObject({ created: true });

    const second = await sendTo(fixture, {
      payload: { email: address, lastName: "Updated" },
    });
    expect(second.status, second.body).toBe(200);
    expect(JSON.parse(second.body)).toMatchObject({ created: false });

    // The processor rejects a payload without an email (422, not retried)
    const rejected = await sendTo(fixture, { payload: { firstName: "No" } });
    expect(rejected.status, rejected.body).toBe(422);

    // "Update existing contacts" is off by default: the second call leaves the contact unchanged
    await new ContactsAdminPage(page).expectContact(address, "Inline");
  });

  test("rejects unsigned, wrongly signed, and expired calls (401)", async ({
    page,
  }) => {
    const fixture = await setUp(page, "auth", { processor: logProcessor });

    const unsigned = await receiver.send({
      url: fixture.url,
      payload: { hello: "unsigned" },
    });
    expect(unsigned.status, unsigned.body).toBe(401);

    const wrongSecret = await sendTo(fixture, {
      secret: newSecret(),
      payload: { hello: "wrong secret" },
    });
    expect(wrongSecret.status, wrongSecret.body).toBe(401);

    const badSignature = await sendTo(fixture, {
      signature: "v1,AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=",
      payload: { hello: "bad signature" },
    });
    expect(badSignature.status, badSignature.body).toBe(401);

    const expired = await sendTo(fixture, {
      timestamp: Math.floor(Date.now() / 1000) - 10 * 60,
      payload: { hello: "expired" },
    });
    expect(expired.status, expired.body).toBe(401);
    expect(expired.body).not.toContain("timestamp");

    // Unauthenticated calls get at most one call log row per reason and minute (wrong secret and bad signature
    // share "No webhook-signature matches"), with the reason
    const rejectedRows = await callLogRows(page, fixture, "Rejected");
    await expect(rejectedRows).toHaveCount(3);
    await expect(
      rejectedRows.filter({ hasText: "No webhook-signature matches" }),
    ).toHaveCount(1);
    await expect(
      rejectedRows.filter({ hasText: "older than the allowed" }),
    ).toHaveCount(1);
  });

  test("a duplicate webhook-id is accepted but processed once", async ({
    page,
  }) => {
    const fixture = await setUp(page, "dupe", { inline: true });
    const address = email("dupe");
    const messageId = `msg_e2e_${Date.now().toString(36)}`;

    const first = await sendTo(fixture, {
      messageId,
      payload: { email: address, firstName: "Once" },
    });
    expect(first.status, first.body).toBe(200);
    expect(JSON.parse(first.body)).toMatchObject({ created: true });

    const second = await sendTo(fixture, {
      messageId,
      payload: { email: address, firstName: "Once" },
    });
    expect(second.status, second.body).toBe(200);
    expect(JSON.parse(second.body)).toEqual({ messageId, duplicate: true });

    await expect(await callLogRows(page, fixture, "Duplicate")).toHaveCount(1);
    await expect(await callLogRows(page, fixture, "Succeeded")).toHaveCount(1);
  });

  test("a duplicate of a queued call is not processed again", async ({
    page,
  }) => {
    const fixture = await setUp(page, "qdupe");
    const address = email("qdupe");
    const messageId = `msg_e2e_${Date.now().toString(36)}`;

    const first = await sendTo(fixture, {
      messageId,
      payload: { email: address, firstName: "Queued once" },
    });
    expect(first.status, first.body).toBe(202);
    const second = await sendTo(fixture, {
      messageId,
      payload: { email: address, firstName: "Queued once" },
    });
    expect(second.status, second.body).toBe(200);
    expect(JSON.parse(second.body)).toMatchObject({ duplicate: true });

    await new ContactsAdminPage(page).expectContact(address, "Queued once");
    // Accepted call + one processing run; the duplicate is logged but never queued
    await expect(async () => {
      await expect(await callLogRows(page, fixture, "Succeeded")).toHaveCount(
        2,
        { timeout: 2_000 },
      );
    }).toPass({ timeout: 30_000 });
    await expect(await callLogRows(page, fixture, "Duplicate")).toHaveCount(1);
  });

  test("API key authentication", async ({ page }) => {
    const fixture = await setUp(page, "apikey", {
      apiKey: true,
      inline: true,
    });
    const address = email("apikey");

    const valid = await sendTo(fixture, {
      apiKeyMode: true,
      headers: { "X-Request-Id": `req-${Date.now()}` },
      payload: { email: address, firstName: "Keyed" },
    });
    expect(valid.status, valid.body).toBe(200);
    expect(JSON.parse(valid.body)).toMatchObject({ created: true });

    // The sender's delivery ID header is the idempotency key
    const repeated = await sendTo(fixture, {
      apiKeyMode: true,
      headers: { "X-Request-Id": valid.request.headers["x-request-id"] },
      payload: { email: address, firstName: "Keyed" },
    });
    expect(repeated.status, repeated.body).toBe(200);
    expect(JSON.parse(repeated.body)).toMatchObject({ duplicate: true });

    const invalid = await receiver.send({
      url: fixture.url,
      apiKey: "whk_not-the-key",
      payload: { email: address },
    });
    expect(invalid.status, invalid.body).toBe(401);

    const missing = await receiver.send({
      url: fixture.url,
      payload: { email: address },
    });
    expect(missing.status, missing.body).toBe(401);
  });

  test("rejects an oversized payload (413)", async ({ page }) => {
    const fixture = await setUp(page, "size", {
      processor: logProcessor,
      maxPayloadBytes: 1024,
    });

    const small = await sendTo(fixture, { payload: { text: "x".repeat(500) } });
    expect(small.status, small.body).toBe(202);

    const large = await sendTo(fixture, {
      payload: { text: "x".repeat(2048) },
    });
    expect(large.status, large.body).toBe(413);
  });

  test("a large queued body is processed (blob storage or queue row)", async ({
    page,
  }) => {
    const fixture = await setUp(page, "large");
    const address = email("large");

    // Above LargeBodyThresholdBytes (48 KB): Azure transport stores the body in the blob container
    const result = await sendTo(fixture, {
      payload: {
        email: address,
        firstName: "Large",
        padding: "x".repeat(80 * 1024),
      },
    });
    expect(result.status, result.body).toBe(202);
    await new ContactsAdminPage(page).expectContact(address, "Large");
  });

  test("a burst over the rate limit gets 429 with Retry-After", async ({
    page,
  }) => {
    const fixture = await setUp(page, "rate", {
      processor: logProcessor,
      rateLimitPerMinute: 5,
    });

    const burst = await receiver.sendBatch({
      url: fixture.url,
      secret: fixture.secret,
      payload: { hello: "burst" },
      count: 12,
      parallelism: 4,
    });
    expect(burst.statusCounts["202"]).toBe(5);
    expect(burst.statusCounts["429"]).toBe(7);

    const limited = await sendTo(fixture, { payload: { hello: "again" } });
    expect(limited.status).toBe(429);
    expect(Number(limited.headers["retry-after"])).toBeGreaterThan(0);
  });

  test("a disabled webhook answers 404", async ({ page }) => {
    const fixture = await setUp(page, "disabled", {
      processor: logProcessor,
      disabled: true,
    });

    const result = await sendTo(fixture, { payload: { hello: "disabled" } });
    expect(result.status).toBe(404);
    expect(result.body).toBe("");
  });
});
