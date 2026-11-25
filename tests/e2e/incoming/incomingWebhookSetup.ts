import { expect, type Page } from "@playwright/test";
import {
  type CreatedWebhook,
  readCopyableValue,
  uniqueWebhookName,
  WebhooksAdminPage,
} from "../admin/webhooksAdminPage";
import { listingEmptyState, searchListing } from "../shared/adminListing";
import { adminBaseUrl } from "../shared/config";
import {
  receiver,
  type SendRequest,
  type SendResult,
} from "../shared/receiver";

// Sets up an incoming webhook through the administration (the way an administrator does). The receiver
// (examples/WebhookReceiver) then plays the external system: it signs and posts calls to the endpoint URL.

export const contactUpsertProcessor =
  "Create or update contact (sample) (dancinggoat.contact-upsert)";

export interface IncomingWebhookSetup {
  /** Processor option label; default the contact upsert sample. */
  processor?: string;
  /** Inline processing (default queued). */
  inline?: boolean;
  /** API key header authentication (default Standard Webhooks signature). */
  apiKey?: boolean;
  /** Requests per minute; unset uses the configured default. */
  rateLimitPerMinute?: number;
  /** Largest payload in bytes; unset uses the configured default. */
  maxPayloadBytes?: number;
  /** Leave the webhook disabled. */
  disabled?: boolean;
}

export interface IncomingWebhookFixture {
  webhook: CreatedWebhook;
  /** Endpoint URL shown on the General tab. */
  url: string;
  /** Signing secret (Standard Webhooks) or API key. */
  secret: string;
}

export async function createIncomingWebhook(
  page: Page,
  prefix: string,
  setup: IncomingWebhookSetup = {},
): Promise<IncomingWebhookFixture> {
  const admin = new WebhooksAdminPage(page);
  const webhook = await admin.create("incoming", uniqueWebhookName(prefix));

  // Authentication first, so the webhook never accepts calls without a credential
  await admin.gotoTab(webhook, "Authentication");
  if (setup.apiKey) {
    await admin.choose("AuthType", "API key header");
    await admin.save();
    await admin.expectMessage(/saved/i);
  }
  const secretField = admin.secret();
  await secretField.generateButton.click();
  await expect(secretField.value).toContainText(
    setup.apiKey ? "whk_" : "whsec_",
  );
  const secret = await readCopyableValue(secretField.value);

  await admin.gotoTab(webhook, "General");
  const url = await endpointUrl(page);
  await admin.choose(
    "ProcessorCodeName",
    setup.processor ?? contactUpsertProcessor,
  );
  if (setup.inline) {
    await admin.choose("ProcessingMode", "Inline (process during the request)");
  }
  if (setup.rateLimitPerMinute !== undefined) {
    await admin
      .field("RateLimitPerMinute")
      .fill(String(setup.rateLimitPerMinute));
  }
  if (setup.maxPayloadBytes !== undefined) {
    await admin.field("MaxPayloadBytes").fill(String(setup.maxPayloadBytes));
  }
  if (!setup.disabled) {
    await page.getByText("Enabled", { exact: true }).click();
  }
  await admin.save();
  await admin.expectMessage(/saved/i);

  return { webhook, url, secret };
}

// The endpoint URL field on the General tab
async function endpointUrl(page: Page): Promise<string> {
  const pattern = /https?:\/\/\S+\/webhooks\/in\/[0-9a-f-]{36}/i;
  const field = page.getByText(pattern).first();
  await expect(field).toBeVisible({ timeout: 30_000 });
  const match = pattern.exec(await readCopyableValue(field));
  if (!match) {
    throw new Error("No endpoint URL on the General tab.");
  }
  return match[0];
}

export async function removeIncomingWebhook(
  page: Page,
  fixture: IncomingWebhookFixture,
): Promise<void> {
  await new WebhooksAdminPage(page).deleteIfExists(fixture.webhook);
}

/** Sends a call as the external system: signed with the secret, or with the API key. */
export function sendTo(
  fixture: IncomingWebhookFixture,
  request: Omit<SendRequest, "url"> & { apiKeyMode?: boolean } = {},
): Promise<SendResult> {
  const { apiKeyMode, ...rest } = request;
  return receiver.send({
    url: fixture.url,
    ...(apiKeyMode ? { apiKey: fixture.secret } : { secret: fixture.secret }),
    ...rest,
  });
}

/** A unique email for a contact created by a test. */
export const uniqueEmail = (prefix: string): string =>
  `e2e-${prefix}-${Date.now().toString(36)}${Math.floor(Math.random() * 1e6).toString(36)}@localhost.local`;

// Contacts application (built-in): find and delete contacts by email
export class ContactsAdminPage {
  constructor(private readonly page: Page) {}

  async search(email: string): Promise<void> {
    await searchListing(
      this.page,
      `${adminBaseUrl}/contact-management/contacts`,
      email,
    );
  }

  row(email: string) {
    return this.page.getByRole("row").filter({ hasText: email });
  }

  /** Waits until a contact with the email is listed (queued processing runs in the background). */
  async expectContact(email: string, text?: string): Promise<void> {
    await expect(async () => {
      await this.search(email);
      await expect(this.row(email)).toHaveCount(1, { timeout: 5_000 });
      if (text) {
        await expect(this.row(email)).toContainText(text);
      }
    }).toPass({ timeout: 60_000 });
  }

  /** Deletes the contacts with the email, if any. */
  async deleteIfExists(email: string): Promise<void> {
    await this.search(email);
    await expect(
      this.row(email).first().or(listingEmptyState(this.page)),
    ).toBeVisible({ timeout: 30_000 });
    while ((await this.row(email).count()) > 0) {
      const count = await this.row(email).count();
      await this.row(email).first().getByTestId("button-Delete").click();
      await this.page
        .getByRole("dialog")
        .getByRole("button", { name: /^(Delete|OK)$/ })
        .click();
      await expect(this.row(email)).toHaveCount(count - 1);
    }
  }
}
