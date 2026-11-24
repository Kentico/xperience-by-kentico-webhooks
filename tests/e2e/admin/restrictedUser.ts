import {
  expect,
  type Browser,
  type Locator,
  type Page,
} from "@playwright/test";
import { adminBaseUrl, appBaseUrl } from "../shared/config";
import { waitForEmailHtml } from "../shared/mailpit";

// A role with some permissions of one application, and an administration user in that role, created through
// the built-in Role management and Users applications (invitation email read from Mailpit). Selectors for those
// applications live here. Call cleanup() when the test ends, also after a failure part way through.
export class RestrictedUser {
  readonly roleName: string;
  readonly userName: string;
  readonly email: string;
  private userPage: Page | undefined;

  constructor(private readonly adminPage: Page) {
    const suffix = `${Date.now().toString(36)}${Math.floor(Math.random() * 1e6).toString(36)}`;
    this.roleName = `E2E webhooks role ${suffix}`;
    this.userName = `e2e-webhooks-${suffix}`;
    this.email = `${this.userName}@localhost.local`;
  }

  // Signed-in page of the user (its own browser context)
  get page(): Page {
    if (!this.userPage) {
      throw new Error("Call create() first.");
    }
    return this.userPage;
  }

  async create(
    browser: Browser,
    applicationName: string,
    permissions: string[],
  ): Promise<void> {
    await this.createRole(applicationName, permissions);
    await this.invite();

    const html = await waitForEmailHtml(this.email);
    const link = /href="([^"]*\/admin\/register[^"]*)"/.exec(html)?.[1];
    if (!link) {
      throw new Error("The invitation email has no registration link.");
    }

    const context = await browser.newContext({ baseURL: appBaseUrl });
    this.userPage = await context.newPage();
    await this.userPage.goto(link.replaceAll("&amp;", "&"));
    await this.userPage.locator('input[name="userName"]').fill(this.userName);
    // A throwaway password for this test user only
    await this.userPage
      .getByTestId("register-password")
      .fill(`E2e-${this.userName}-${Math.random().toString(36).slice(2)}!`);
    await this.userPage.getByTestId("sign-up-button").click();
    await expect(this.userPage).not.toHaveURL(/register/, { timeout: 30_000 });
  }

  // Deletes the user and the role when they exist
  async cleanup(): Promise<void> {
    await this.userPage?.context().close();

    await this.adminPage.goto(`${adminBaseUrl}/users/list`);
    await deleteListingRowIfExists(this.adminPage, this.email);

    await this.adminPage.goto(`${adminBaseUrl}/roles/list`);
    await deleteListingRowIfExists(this.adminPage, this.roleName);
  }

  private async createRole(
    applicationName: string,
    permissions: string[],
  ): Promise<void> {
    const page = this.adminPage;
    await page.goto(`${adminBaseUrl}/roles/list/create`);
    await page.getByRole("textbox", { name: "Role name" }).fill(this.roleName);
    await page.getByRole("button", { name: "Save", exact: true }).click();
    // Wait for the new role's edit URL and build the permissions URL from its ID (never from a URL read too early)
    const roleEditUrl = /\/roles\/list\/(\d+)\/general$/;
    await page.waitForURL(roleEditUrl, { timeout: 30_000 });
    const roleId = roleEditUrl.exec(page.url())?.[1];
    if (!roleId) {
      throw new Error(`No role ID in ${page.url()}.`);
    }

    await page.goto(`${adminBaseUrl}/roles/list/${roleId}/permissions`);
    // The add button works only after the (empty) permission list loaded
    await expect(page.getByText("There are no records to display")).toBeVisible(
      {
        timeout: 30_000,
      },
    );
    // Under load the first click can land before the page reacts: click until the permission set row shows
    const applicationSelect = page.getByTestId("application-item-selector");
    await expect(async () => {
      if (!(await applicationSelect.first().isVisible())) {
        await page.getByRole("button", { name: "Add permission set" }).click();
      }
      await expect(applicationSelect.first()).toBeVisible({ timeout: 3_000 });
    }).toPass({ timeout: 60_000 });
    // The application list items are not options; the name shows only in the open list until one is chosen
    const applicationOption = page
      .getByText(applicationName, { exact: true })
      .last();
    await openUntilVisible(applicationSelect.first(), applicationOption);
    await applicationOption.click();

    // View is selected with the application; add the others. The permission drop-down fills only after the
    // application choice reached the page: a click before that opens nothing, so open it until the option shows.
    const permissionSelect = page.getByTestId("permission-item-selector");
    for (const permission of permissions.filter((p) => p !== "View")) {
      const option = page.getByRole("option", {
        name: permission,
        exact: true,
      });
      await openUntilVisible(permissionSelect, option);
      await option.click();
    }
    await page.getByText("allow users to", { exact: true }).click();
    await page.getByRole("button", { name: "Save", exact: true }).click();
    await expect(
      page.getByRole("button", { name: "Save", exact: true }),
    ).toBeDisabled();
  }

  private async invite(): Promise<void> {
    const page = this.adminPage;
    await page.goto(`${adminBaseUrl}/users/list/create`);
    const dialog = page.getByRole("dialog");
    await dialog
      .getByRole("textbox", { name: "New user email" })
      .fill(this.email);
    await dialog.getByRole("combobox").last().click();
    await page
      .getByRole("option", { name: this.roleName, exact: true })
      .click();
    await dialog.getByText("Send invitation", { exact: true }).click();
    await dialog.getByRole("button", { name: "Send", exact: true }).click();
    await expect(dialog).toHaveCount(0);
  }
}

// Clicks a drop-down until the option shows: under load a click can land before the drop-down reacts
async function openUntilVisible(
  dropDown: Locator,
  option: Locator,
): Promise<void> {
  await expect(async () => {
    if (!(await option.isVisible())) {
      await dropDown.click();
    }
    await expect(option).toBeVisible({ timeout: 3_000 });
  }).toPass({ timeout: 60_000 });
}

async function deleteListingRowIfExists(
  page: Page,
  text: string,
): Promise<void> {
  // Wait for the listing data (users and roles always have rows) before deciding the row is missing. The
  // built-in user listing search does not match e-mail addresses, so the row is found without it.
  await expect(page.getByTestId("button-Delete").first()).toBeVisible({
    timeout: 30_000,
  });
  const row = page.getByRole("row").filter({ hasText: text });
  if ((await row.count()) === 0) {
    return;
  }
  await row.getByTestId("button-Delete").click();
  await page
    .getByRole("dialog")
    .getByRole("button", { name: /^(Delete|OK)$/ })
    .click();
  await expect(row).toHaveCount(0);
}
