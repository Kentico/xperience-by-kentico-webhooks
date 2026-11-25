import { expect, test } from "@playwright/test";
import { receiverBaseUrl } from "../shared/config";
import { RestrictedUser } from "./restrictedUser";
import {
  applicationName,
  type CreatedWebhook,
  readCopyableValue,
  uniqueWebhookName,
  WebhooksAdminPage,
} from "./webhooksAdminPage";

// The Webhooks (Labs) administration: listings, create/edit tabs, validation, show-once secrets,
// change history, and what a View-only role sees. Every test deletes the webhooks it creates so the
// CI repository keeps no test data.

const targetUrl = `${receiverBaseUrl}/hooks/e2e-admin`;

test.describe("Webhooks (Labs) application", () => {
  const created: CreatedWebhook[] = [];

  test.afterEach(async ({ page }) => {
    const admin = new WebhooksAdminPage(page);
    for (const webhook of created.splice(0)) {
      await admin.deleteIfExists(webhook);
    }
  });

  test("is listed in the Development category with the (Labs) suffix", async ({
    page,
  }) => {
    const admin = new WebhooksAdminPage(page);

    await admin.gotoViaNavigation();

    await expect(admin.sideNavigationLink("Outgoing webhooks")).toBeVisible();
    await expect(admin.sideNavigationLink("Incoming webhooks")).toBeVisible();
    await expect(page.getByText(applicationName).first()).toBeVisible();
  });

  test("creates, edits, filters, and deletes an outgoing webhook", async ({
    page,
  }) => {
    const admin = new WebhooksAdminPage(page);
    const names = uniqueWebhookName("out");
    const webhook = await admin.create("outgoing", { ...names, targetUrl });
    created.push(webhook);

    // General: the new webhook has no signing secret yet
    await admin.expectMessage("No signing secret");
    await admin.field("Description").fill("Edited by the e2e test");
    await page.getByText("Enabled", { exact: true }).click();
    await admin.save();
    await admin.expectMessage(/saved/i);

    // Filters
    await admin.gotoTab(webhook, "Filters");
    await admin.select("events", ["Page published (page.published)"]);
    await admin.field("CustomEventNames").fill("order-shipped");
    await admin.save();
    await admin.expectMessage(/saved/i);
    await page.reload();
    await expect(
      page.getByText("Page published (page.published)"),
    ).toBeVisible();
    await expect(admin.field("CustomEventNames")).toHaveValue("order-shipped");

    // Listing columns
    await admin.gotoListing("outgoing");
    const row = admin.listingRow(webhook.name);
    await expect(row).toContainText(new URL(targetUrl).host);
    await expect(row).toContainText("page.published +1 more");
    await expect(row).toContainText("Active");

    // Change history records the administrator, not "system"
    await admin.gotoTab(webhook, "Change history");
    const history = admin.changeHistoryRows();
    await expect(admin.changeHistoryRowsWithAction("Created")).toHaveCount(1);
    await expect(admin.changeHistoryRowsWithAction("Enabled")).toHaveCount(1);
    await expect(admin.changeHistoryRowsWithAction("Updated")).toHaveCount(1);
    await expect(history.filter({ hasText: "system" })).toHaveCount(0);
    // Every row was made by the signed-in administrator
    await expect(history.filter({ hasText: "administrator" })).toHaveCount(3);

    await admin.deleteFromListing(webhook);
  });

  test("creates, edits, and deletes an incoming webhook with its endpoint URL", async ({
    page,
  }) => {
    const admin = new WebhooksAdminPage(page);
    const webhook = await admin.create("incoming", uniqueWebhookName("in"));
    created.push(webhook);

    const endpoint = page.getByTestId("EndpointUrl-copyable");
    await expect(endpoint).toContainText(
      /\/webhooks\/in\/[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/,
    );
    await expect(
      page.getByTestId("EndpointUrl-copyable").getByRole("button", {
        name: "Copy",
      }),
    ).toBeEnabled();

    await admin.field("Description").fill("Edited by the e2e test");
    await admin.save();
    await admin.expectMessage(/saved/i);

    await admin.gotoTab(webhook, "Authentication");
    await admin.field("IpAllowlist").fill("203.0.113.0/24\n198.51.100.7");
    await admin.save();
    await admin.expectMessage(/saved/i);

    await admin.gotoListing("incoming");
    await expect(admin.listingRow(webhook.name)).toContainText("kentico.log");

    await admin.deleteFromListing(webhook);
  });

  test("rejects invalid values", async ({ page }) => {
    const admin = new WebhooksAdminPage(page);

    // Not an absolute URL (http to the local receiver is allowed only because DancingGoat allows insecure targets)
    const names = uniqueWebhookName("bad");
    await page.goto(`${admin.listingUrl("outgoing")}/create`);
    await admin.field("Name").fill(names.name);
    await admin.field("CodeName").fill(names.codeName);
    await admin.field("TargetUrl").fill("not a url");
    await page.getByRole("button", { name: "Create", exact: true }).click();
    await admin.expectMessage("The URL must be absolute");
    await expect(page).toHaveURL(/\/outgoing\/create$/);

    // Duplicate code name
    const webhook = await admin.create("incoming", uniqueWebhookName("dup"));
    created.push(webhook);
    await page.goto(`${admin.listingUrl("incoming")}/create`);
    await admin.field("Name").fill(`${webhook.name} copy`);
    await admin.field("CodeName").fill(webhook.codeName);
    await page.getByRole("button", { name: "Create", exact: true }).click();
    await admin.expectMessage(
      `An incoming webhook with code name '${webhook.codeName}' already exists.`,
    );

    // IP allowlist entry that is not an address or CIDR range
    await admin.gotoTab(webhook, "Authentication");
    await admin.field("IpAllowlist").fill("999.1.1.1");
    await admin.save();
    await admin.expectMessage("'999.1.1.1' is not a valid IP address");
  });

  test("shows a generated signing secret once and records the rotation", async ({
    page,
  }) => {
    const admin = new WebhooksAdminPage(page);
    const webhook = await admin.create("outgoing", {
      ...uniqueWebhookName("secret"),
      targetUrl,
    });
    created.push(webhook);

    await admin.gotoTab(webhook, "Authentication");
    const secret = admin.secret();
    await expect(secret.root).toContainText("No signing secret yet.");
    await secret.generateButton.click();

    await expect(secret.value).toContainText("whsec_");
    const value = await readCopyableValue(secret.value);
    expect(value).toMatch(/^whsec_[A-Za-z0-9+/=]+$/);
    const hint = value.slice(-4);
    await expect(secret.root).toContainText(`ends with …${hint}`);

    // Gone after a reload: only the hint remains
    await page.reload();
    await expect(secret.root).toContainText(`ends with …${hint}`);
    await expect(secret.value).toHaveCount(0);
    await expect(page.getByText(value)).toHaveCount(0);

    // Rotation keeps the previous secret valid for a while
    await secret.rotateButton.click();
    await secret.confirmRotateButton.click();
    await expect(secret.value).toContainText("whsec_");
    expect(await readCopyableValue(secret.value)).not.toBe(value);
    await expect(secret.root).toContainText(
      "The previous signing secret expires at",
    );

    await admin.gotoTab(webhook, "Change history");
    const history = admin.changeHistoryRows();
    await expect(
      admin.changeHistoryRowsWithAction("Secret changed"),
    ).toHaveCount(2);
    await expect(
      history.filter({ hasText: "Signing secret: changed" }).first(),
    ).toContainText("administrator");
    // Secret values never appear in the history
    await expect(page.getByText(value)).toHaveCount(0);
  });

  test("generates an API key for an incoming webhook", async ({ page }) => {
    const admin = new WebhooksAdminPage(page);
    const webhook = await admin.create("incoming", uniqueWebhookName("key"));
    created.push(webhook);

    await admin.gotoTab(webhook, "Authentication");
    await admin.choose("AuthType", "API key header");
    await admin.field("ApiKeyHeaderName").fill("X-Partner-Key");
    await admin.save();
    await admin.expectMessage(/saved/i);

    const secret = admin.secret();
    await secret.generateButton.click();
    await expect(secret.value).toContainText("whk_");
    expect(await readCopyableValue(secret.value)).toMatch(
      /^whk_[A-Za-z0-9_-]+$/,
    );
  });
});

test.describe("View-only role", () => {
  let user: RestrictedUser | undefined;
  let webhook: CreatedWebhook | undefined;

  test.afterEach(async ({ page }) => {
    const admin = new WebhooksAdminPage(page);
    if (webhook) {
      await admin.deleteIfExists(webhook);
      webhook = undefined;
    }
    if (user) {
      await user.cleanup();
      user = undefined;
    }
  });

  // Secrets need Update (there is no separate secrets permission): View sees only the hint and can't rotate
  test("cannot see or rotate a secret", async ({ page, browser }) => {
    const admin = new WebhooksAdminPage(page);
    webhook = await admin.create("outgoing", {
      ...uniqueWebhookName("perm"),
      targetUrl,
    });
    await admin.gotoTab(webhook, "Authentication");
    await admin.secret().generateButton.click();
    await expect(admin.secret().value).toContainText("whsec_");
    const value = await readCopyableValue(admin.secret().value);
    const hint = value.slice(-4);

    const restricted = new RestrictedUser(page);
    user = restricted;
    await restricted.create(browser, applicationName, ["View"]);

    const userAdmin = new WebhooksAdminPage(restricted.page);
    await userAdmin.gotoListing("outgoing");
    // No Create permission: no create button
    await expect(
      restricted.page.getByText("New outgoing webhook", { exact: true }),
    ).toHaveCount(0);

    await userAdmin.gotoTab(webhook, "Authentication");
    const secret = userAdmin.secret();
    await expect(secret.root).toContainText(`ends with …${hint}`);
    await expect(secret.rotateButton).toBeDisabled();
    await expect(secret.value).toHaveCount(0);
    await expect(restricted.page.getByText(value)).toHaveCount(0);
  });
});
