import { expect, type Locator, type Page } from "@playwright/test";
import {
  applicationSlug,
  type CreatedWebhook,
  WebhooksAdminPage,
} from "../admin/webhooksAdminPage";
import { adminBaseUrl } from "../shared/config";

// Custom pages of the Webhooks (Labs) application (UIPages/Dashboard, UIPages/CallLog, UIPages/TestConsole) and the
// React templates in Client/src.

export const dashboardUrl = `${adminBaseUrl}/${applicationSlug}/dashboard`;
export const callLogUrl = `${adminBaseUrl}/${applicationSlug}/call-log`;
export const testConsoleUrl = `${adminBaseUrl}/${applicationSlug}/test-console`;

export class OperationsPages {
  constructor(private readonly page: Page) {}

  async gotoDashboard(): Promise<void> {
    await this.page.goto(dashboardUrl);
    await expect(this.page.getByTestId("webhooks-dashboard")).toBeVisible({
      timeout: 30_000,
    });
  }

  async gotoTestConsole(): Promise<void> {
    await this.page.goto(testConsoleUrl);
    await expect(this.page.getByTestId("test-console")).toBeVisible({
      timeout: 30_000,
    });
  }

  /**
   * Opens the newest call of a webhook with the given status from its Call log tab (rows open the detail page).
   */
  async openCall(webhook: CreatedWebhook, status: string): Promise<void> {
    const admin = new WebhooksAdminPage(this.page);
    await expect(async () => {
      await admin.gotoTab(webhook, "Call log");
      await expect(
        this.page.getByRole("row").filter({ hasText: status }).first(),
      ).toBeVisible({ timeout: 5_000 });
    }).toPass({ timeout: 60_000 });
    await this.page
      .getByRole("row")
      .filter({ hasText: status })
      .first()
      .click();
    await expect(this.page.getByTestId("call-log-detail")).toBeVisible({
      timeout: 30_000,
    });
  }

  detailButton(name: string): Locator {
    return this.page
      .getByTestId("call-log-detail")
      .getByRole("button", { name, exact: true })
      .first();
  }

  /** Chooses an option of a Select (admin components) wrapped in an element with the test id. */
  async chooseInSelect(testId: string, option: string): Promise<void> {
    await this.page.getByTestId(testId).locator("input").click();
    await this.page.getByText(option, { exact: true }).last().click();
  }
}
