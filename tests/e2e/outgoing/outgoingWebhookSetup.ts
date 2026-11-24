import { expect, type Page } from "@playwright/test";
import {
  type CreatedWebhook,
  readCopyableValue,
  uniqueWebhookName,
  WebhooksAdminPage,
} from "../admin/webhooksAdminPage";
import { appBaseUrl } from "../shared/config";
import {
  hookUrl,
  receiver,
  type RecordedRequest,
  uniqueEndpointName,
} from "../shared/receiver";

// Sets up an outgoing webhook through the administration (the way an administrator does) and points it at a
// receiver endpoint (examples/WebhookReceiver) that verifies its signature with the generated secret.

export interface OutgoingWebhookSetup {
  /** Built-in events by option label, for example "Page published (page.published)". */
  events?: string[];
  /** Custom event names without the custom. prefix. */
  customEvents?: string[];
  /** Content type filter, by option label. */
  contentTypes?: string[];
  /** Object type filter, by option label. */
  objectTypes?: string[];
  /** Attempts per delivery; 0 or unset uses the configured default. */
  maxAttempts?: number;
  /** "Send in batches" (default on in the administration). */
  batching?: boolean;
  /** Transformer option label, for example "Chat message (sample) (dancinggoat.chat-message)". */
  transformer?: string;
}

export interface OutgoingWebhookFixture {
  webhook: CreatedWebhook;
  endpoint: string;
  secret: string;
}

export async function createOutgoingWebhook(
  page: Page,
  prefix: string,
  setup: OutgoingWebhookSetup,
): Promise<OutgoingWebhookFixture> {
  const admin = new WebhooksAdminPage(page);
  const endpoint = uniqueEndpointName(`out-${prefix}`);
  const webhook = await admin.create("outgoing", {
    ...uniqueWebhookName(prefix),
    targetUrl: hookUrl(endpoint),
  });

  // Authentication: a signing secret, given to the receiver
  await admin.gotoTab(webhook, "Authentication");
  const secretField = admin.secret();
  await secretField.generateButton.click();
  await expect(secretField.value).toContainText("whsec_");
  const secret = await readCopyableValue(secretField.value);
  await receiver.putEndpoint(endpoint, { secret });

  // Filters: what the webhook subscribes to
  await admin.gotoTab(webhook, "Filters");
  if (setup.events?.length) {
    await admin.select("events", setup.events);
  }
  if (setup.contentTypes?.length) {
    await admin.select("content-types", setup.contentTypes);
  }
  if (setup.objectTypes?.length) {
    await admin.select("object-types", setup.objectTypes);
  }
  if (setup.customEvents?.length) {
    await admin.field("CustomEventNames").fill(setup.customEvents.join(", "));
  }
  await admin.save();
  await admin.expectMessage(/saved/i);

  // General: delivery settings, then enable (last, so no event arrives before the filters are set)
  await admin.gotoTab(webhook, "General");
  if (setup.transformer) {
    await admin.choose("TransformerCodeName", setup.transformer);
  }
  if (setup.maxAttempts !== undefined) {
    await admin.field("MaxAttempts").fill(String(setup.maxAttempts));
  }
  if (setup.batching === false) {
    await page.getByText("Send in batches", { exact: true }).click();
  }
  await page.getByText("Enabled", { exact: true }).click();
  await admin.save();
  await admin.expectMessage(/saved/i);

  return { webhook, endpoint, secret };
}

/** Deletes the webhook and the receiver's endpoint and recordings. */
export async function removeOutgoingWebhook(
  page: Page,
  fixture: OutgoingWebhookFixture,
): Promise<void> {
  await new WebhooksAdminPage(page).deleteIfExists(fixture.webhook);
  await receiver.clearRequests(fixture.endpoint);
  await receiver.deleteEndpoint(fixture.endpoint);
}

/**
 * Raises custom.{name} through DancingGoat's sample endpoint (Development and CI only), which calls IWebhookEventPublisher.
 */
export async function raiseCustomEvent(
  name: string,
  data: unknown,
  orderingKey?: string,
): Promise<void> {
  const query = orderingKey
    ? `?orderingKey=${encodeURIComponent(orderingKey)}`
    : "";
  const response = await fetch(
    `${appBaseUrl}/dancinggoat-webhooks/events/${encodeURIComponent(name)}${query}`,
    {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(data),
    },
  );
  expect(response.status, await response.text()).toBe(202);
}

export interface WebhookPayload {
  id?: string;
  type: string;
  timestamp: string;
  data: Record<string, unknown>;
}

/** Payloads of a recorded request: one for a single event, several for a batch (JSON array). */
export function payloads(request: RecordedRequest): WebhookPayload[] {
  const body = JSON.parse(request.bodyText ?? "null") as
    WebhookPayload | WebhookPayload[];
  return Array.isArray(body) ? body : [body];
}

/** Every payload received on an endpoint, in arrival order (batches flattened). */
export function allPayloads(requests: RecordedRequest[]): WebhookPayload[] {
  return requests
    .filter((r) => r.response.status >= 200 && r.response.status < 300)
    .flatMap(payloads);
}

/** A unique custom event name for one test. */
export const uniqueEventName = (prefix: string): string =>
  `e2e-${prefix}-${Date.now().toString(36)}${Math.floor(Math.random() * 1e6).toString(36)}`;

/**
 * Waits a fixed time. Only for checks that something does NOT happen within a period (a held delivery) or to let
 * events pile up behind a slow request; everything else waits for a condition.
 */
export const sleep = (ms: number): Promise<void> =>
  new Promise((resolve) => setTimeout(resolve, ms));
