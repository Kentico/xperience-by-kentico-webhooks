import { expect, type Locator, type Page } from "@playwright/test";
import { listingEmptyState, searchListing } from "../shared/adminListing";
import { adminBaseUrl } from "../shared/config";
import { AdminShellPage } from "./adminShellPage";

// The "Webhooks (Labs)" application (src/Kentico.Xperience.Labs.Webhooks.Admin/UIPages). Form fields are found by
// their test id, which the admin sets to the model property name (for example "TargetUrl").

export const applicationName = "Webhooks (Labs)";
export const applicationSlug = "webhooks";
export const categoryName = "Development";

export type WebhookKind = "outgoing" | "incoming";

export type WebhookTab =
  | "General"
  | "Filters"
  | "Authentication"
  | "Notifications"
  | "Settings"
  | "Call log"
  | "Change history";

const tabSlugs: Record<WebhookTab, string> = {
  General: "general",
  Filters: "filters",
  Authentication: "authentication",
  Notifications: "notifications",
  Settings: "settings",
  "Call log": "call-log",
  "Change history": "change-history",
};

export interface CreatedWebhook {
  readonly kind: WebhookKind;
  readonly id: number;
  readonly name: string;
  readonly codeName: string;
}

// Unique name and code name for a test webhook
export function uniqueWebhookName(prefix: string): {
  name: string;
  codeName: string;
} {
  const suffix = `${Date.now().toString(36)}${Math.floor(Math.random() * 1e6).toString(36)}`;
  return {
    name: `E2E ${prefix} ${suffix}`,
    codeName: `e2e_${prefix}_${suffix}`,
  };
}

export class WebhooksAdminPage {
  constructor(private readonly page: Page) {}

  listingUrl(kind: WebhookKind): string {
    return `${adminBaseUrl}/${applicationSlug}/${kind}`;
  }

  tabUrl(webhook: CreatedWebhook, tab: WebhookTab): string {
    return `${this.listingUrl(webhook.kind)}/${webhook.id}/${tabSlugs[tab]}`;
  }

  field(name: string): Locator {
    return this.page.getByTestId(name);
  }

  get saveButton(): Locator {
    return this.page.getByRole("button", { name: "Save", exact: true });
  }

  // Opens the application from the Development category of the shell navigation
  async gotoViaNavigation(): Promise<void> {
    const shell = new AdminShellPage(this.page);
    await shell.goto();
    await shell.expectSignedIn();
    await shell.openCategory(categoryName);
    await this.page
      .locator(`a[href$="/admin/${applicationSlug}"]`)
      .filter({ hasText: applicationName })
      .first()
      .click();
    await expect(this.page).toHaveURL(
      new RegExp(`/admin/${applicationSlug}/dashboard$`, "i"),
    );
  }

  async gotoListing(kind: WebhookKind): Promise<void> {
    await this.page.goto(this.listingUrl(kind));
    await expect(
      this.page
        .getByText(
          kind === "outgoing" ? "Outgoing webhooks" : "Incoming webhooks",
          { exact: true },
        )
        .last(),
    ).toBeVisible({ timeout: 30_000 });
  }

  // Waits until the listing shows rows or its empty state
  async waitForListingData(): Promise<void> {
    await expect(
      this.page
        .getByTestId("button-Delete")
        .first()
        .or(this.page.getByText("There are no records to display")),
    ).toBeVisible({ timeout: 30_000 });
  }

  async gotoTab(webhook: CreatedWebhook, tab: WebhookTab): Promise<void> {
    await this.page.goto(this.tabUrl(webhook, tab));
    await expect(this.page).toHaveURL(this.tabUrl(webhook, tab));
  }

  // Creates a webhook on the create page and waits for its General tab
  async create(
    kind: WebhookKind,
    values: { name: string; codeName: string; targetUrl?: string },
  ): Promise<CreatedWebhook> {
    await this.page.goto(`${this.listingUrl(kind)}/create`);
    await this.field("Name").fill(values.name);
    await this.field("CodeName").fill(values.codeName);
    if (kind === "outgoing") {
      await this.field("TargetUrl").fill(values.targetUrl ?? "");
    }
    await this.page
      .getByRole("button", { name: "Create", exact: true })
      .click();

    await expect(this.page).toHaveURL(
      new RegExp(`/${applicationSlug}/${kind}/\\d+/general$`),
      { timeout: 30_000 },
    );
    const id = Number(/\/(\d+)\/general$/.exec(this.page.url())?.[1]);
    await expect(this.field("Name")).toHaveValue(values.name);
    return { kind, id, name: values.name, codeName: values.codeName };
  }

  async save(): Promise<void> {
    await this.saveButton.click();
  }

  async expectMessage(text: string | RegExp): Promise<void> {
    await expect(this.page.getByText(text).first()).toBeVisible({
      timeout: 15_000,
    });
  }

  // Chooses an option of a drop-down field
  async choose(field: string, option: string): Promise<void> {
    await this.field(field).click();
    await this.page.getByText(option, { exact: true }).last().click();
  }

  // Adds options to a multi-select (general selector) field; its test id is the kebab-case label, for example "events"
  async select(selectorTestId: string, options: string[]): Promise<void> {
    for (const option of options) {
      await this.page.getByTestId(selectorTestId).click();
      await this.page.getByText(option, { exact: true }).last().click();
    }
    await this.page.keyboard.press("Escape");
  }

  listingRow(name: string): Locator {
    return this.page.getByRole("row").filter({ hasText: name });
  }

  // Opens the listing filtered to one webhook name: with many webhooks (parallel tests) the row can be on a later page
  async gotoListingRow(webhook: CreatedWebhook): Promise<void> {
    await searchListing(this.page, this.listingUrl(webhook.kind), webhook.name);
    await expect(
      this.listingRow(webhook.name).first().or(listingEmptyState(this.page)),
    ).toBeVisible({ timeout: 30_000 });
  }

  // Deletes a webhook from its listing (with the confirmation dialog)
  async deleteFromListing(webhook: CreatedWebhook): Promise<void> {
    await this.gotoListingRow(webhook);
    const row = this.listingRow(webhook.name);
    await expect(row).toBeVisible();
    await row.getByTestId("button-Delete").click();
    await this.page
      .getByRole("dialog")
      .getByRole("button", { name: /^(Delete|OK)$/ })
      .click();
    await expect(row).toHaveCount(0);
  }

  // Cleanup that does not fail the test when the webhook is already gone
  async deleteIfExists(webhook: CreatedWebhook): Promise<void> {
    await this.gotoListingRow(webhook);
    if ((await this.listingRow(webhook.name).count()) > 0) {
      await this.deleteFromListing(webhook);
    }
  }

  // Signing secret or API key form component (UIPages/FormComponents/WebhookSecretComponent.cs)
  secret(): {
    readonly root: Locator;
    readonly value: Locator;
    readonly generateButton: Locator;
    readonly rotateButton: Locator;
    readonly confirmRotateButton: Locator;
  } {
    const root = this.page.getByTestId("webhook-secret");
    return {
      root,
      value: root.getByTestId("webhook-secret-value"),
      generateButton: root.getByRole("button", { name: /^Generate / }),
      rotateButton: root.getByRole("button", { name: /^Rotate / }),
      confirmRotateButton: root.getByRole("button", {
        name: "Rotate",
        exact: true,
      }),
    };
  }

  changeHistoryRows(): Locator {
    return this.page.getByRole("row").filter({ hasText: /\d{4}-\d{2}-\d{2}/ });
  }

  // Change history rows with an action ("Created", "Updated", "Enabled", "Secret changed", ...)
  changeHistoryRowsWithAction(action: string): Locator {
    return this.changeHistoryRows().filter({
      has: this.page.getByRole("cell", { name: action, exact: true }),
    });
  }

  sideNavigationLink(name: string): Locator {
    return this.page
      .getByTestId("side-navigation-vertical-menu")
      .getByRole("link", { name, exact: true });
  }
}

// Text of a read-only value shown with a copy button (the value and the button label)
export async function readCopyableValue(container: Locator): Promise<string> {
  const text = await container.innerText();
  return text.replace(/\s*(Copy|Copied)\s*$/i, "").trim();
}
