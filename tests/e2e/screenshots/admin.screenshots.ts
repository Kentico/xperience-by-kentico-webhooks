import { expect, test } from "@playwright/test";
import {
  type CreatedWebhook,
  WebhooksAdminPage,
} from "../admin/webhooksAdminPage";
import { OperationsPages } from "../operations/operationsPages";
import { readCopyableValue } from "../admin/webhooksAdminPage";
import { hookUrl, receiver, uniqueEndpointName } from "../shared/receiver";
import { capture } from "../shared/screenshot";

// README screenshots of the Webhooks (Labs) administration, starting signed in. The webhooks shown are created
// here and deleted at the end, so the CI repository keeps no screenshot data.
test("webhooks administration", async ({ page }) => {
  const admin = new WebhooksAdminPage(page);
  const created: CreatedWebhook[] = [];
  const endpoints: string[] = [];

  try {
    const crm = await admin.create("outgoing", {
      name: "Order updates to CRM",
      codeName: "screenshots_crm_orders",
      targetUrl: "https://crm.example.com/webhooks/xperience",
    });
    created.push(crm);
    await admin
      .field("Description")
      .fill("Sends published product pages and shipped orders to the CRM.");
    await page.getByText("Enabled", { exact: true }).click();
    await admin.save();
    await admin.expectMessage(/saved/i);

    await admin.gotoTab(crm, "Filters");
    await admin.select("events", [
      "Page published (page.published)",
      "Content item published (content.published)",
    ]);
    await admin.field("CustomEventNames").fill("order-shipped");
    await admin.save();
    await admin.expectMessage(/saved/i);

    const chat = await admin.create("outgoing", {
      name: "New pages to team chat",
      codeName: "screenshots_chat_pages",
      targetUrl: "https://chat.example.com/hooks/T0001/B0002",
    });
    created.push(chat);
    await page.getByText("Enabled", { exact: true }).click();
    await admin.save();
    await admin.expectMessage(/saved/i);
    await admin.gotoTab(chat, "Filters");
    await admin.select("events", ["Page published (page.published)"]);
    await admin.save();
    await admin.expectMessage(/saved/i);

    const leads = await admin.create("incoming", {
      name: "Partner portal leads",
      codeName: "screenshots_partner_leads",
    });
    created.push(leads);

    // Outgoing list
    await admin.gotoListing("outgoing");
    await expect(admin.listingRow(crm.name)).toContainText("+2 more");
    await expect(admin.listingRow(chat.name)).toContainText("page.published");
    await capture(page, "admin-outgoing-list", { cropHeight: 420 });

    // Show-once signing secret
    await admin.gotoTab(crm, "Authentication");
    const secret = admin.secret();
    await secret.generateButton.click();
    await expect(secret.value).toContainText("whsec_");
    await page.mouse.click(1, 1);
    await capture(page, "admin-secret-once", { cropHeight: 760 });

    // Outgoing General and Filters tabs (General after the secret, so it shows no "No signing secret" warning)
    await admin.gotoTab(crm, "General");
    await expect(admin.field("Name")).toHaveValue(crm.name);
    await capture(page, "admin-outgoing-general", { fullHeight: 1500 });

    await admin.gotoTab(crm, "Filters");
    await expect(
      page.getByText("Page published (page.published)"),
    ).toBeVisible();
    await capture(page, "admin-outgoing-filters", { fullHeight: 1300 });

    // Incoming list
    await admin.gotoListing("incoming");
    await expect(admin.listingRow(leads.name)).toContainText("Signature");
    await capture(page, "admin-incoming-list", { cropHeight: 360 });

    // Incoming General with the endpoint URL
    await admin.gotoTab(leads, "General");
    await expect(page.getByTestId("EndpointUrl-copyable")).toContainText(
      "/webhooks/in/",
    );
    await capture(page, "admin-incoming-general", { cropHeight: 760 });

    // Change history
    await admin.gotoTab(crm, "Change history");
    await expect(admin.changeHistoryRows().first()).toContainText(
      "Secret changed",
    );
    await capture(page, "admin-change-history", { cropHeight: 520 });

    // Test console: a ping to a webhook whose receiver fails once (503), then answers
    const endpoint = uniqueEndpointName("screens");
    endpoints.push(endpoint);
    const inventory = await admin.create("outgoing", {
      name: "Inventory sync",
      codeName: "screenshots_inventory",
      targetUrl: hookUrl(endpoint),
    });
    created.push(inventory);
    await admin.gotoTab(inventory, "Authentication");
    await admin.secret().generateButton.click();
    await expect(admin.secret().value).toContainText("whsec_");
    const inventorySecret = await readCopyableValue(admin.secret().value);
    await receiver.putEndpoint(endpoint, {
      secret: inventorySecret,
      failNext: 1,
      failStatus: 503,
    });

    const ops = new OperationsPages(page);
    await ops.gotoTestConsole();
    await ops.chooseInSelect("test-console-outgoing-webhook", inventory.name);
    const send = page.getByRole("button", { name: "Send", exact: true });
    const result = page.getByTestId("test-console-send-result");
    await send.click();
    await expect(result).toContainText("503", { timeout: 30_000 });
    await send.click();
    await expect(result).toContainText("Succeeded", { timeout: 30_000 });
    await ops.chooseInSelect("test-console-incoming-webhook", leads.name);
    await page.getByRole("button", { name: "Show request" }).click();
    await expect(page.getByTestId("test-console-curl")).toContainText("curl");
    await page.mouse.click(1, 1);
    await capture(page, "admin-test-console", { fullHeight: 2200 });

    // Call detail of the failed ping: redacted request and the response
    await ops.openCall(inventory, "Failed");
    await expect(page.getByTestId("call-log-request-headers")).toContainText(
      "[redacted]",
    );
    await capture(page, "admin-call-detail", { fullHeight: 1800 });

    // Dashboard
    await ops.gotoDashboard();
    await expect(page.getByTestId("webhooks-calls-chart")).toBeVisible();
    await expect(
      page.getByTestId("webhooks-dashboard-by-webhook"),
    ).toContainText(inventory.name);
    await capture(page, "admin-dashboard", { fullHeight: 1700 });
  } finally {
    for (const webhook of created) {
      await admin.deleteIfExists(webhook);
    }
    for (const endpoint of endpoints) {
      await receiver.clearRequests(endpoint);
      await receiver.deleteEndpoint(endpoint);
    }
  }
});
