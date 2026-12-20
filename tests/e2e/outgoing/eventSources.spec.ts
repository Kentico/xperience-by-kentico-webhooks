import { expect, type Page, test } from "@playwright/test";
import { adminBaseUrl } from "../shared/config";
import { receiver } from "../shared/receiver";
import {
  allPayloads,
  createOutgoingWebhook,
  type OutgoingWebhookFixture,
  removeOutgoingWebhook,
} from "./outgoingWebhookSetup";

// Event sources: Xperience events (objects, forms, reusable content) become deliveries, filtered per webhook.
// Content created here is deleted permanently at the end, so the database and CI repository keep no test data.

const contentHubList = `${adminBaseUrl}/content-hub/1/en/all/list`;

test.describe("Outgoing event sources", () => {
  const fixtures: OutgoingWebhookFixture[] = [];

  test.afterEach(async ({ page }) => {
    for (const fixture of fixtures.splice(0)) {
      await removeOutgoingWebhook(page, fixture);
    }
  });

  test("a live-site form submission raises form.submitted and contact object events", async ({
    page,
    browser,
  }) => {
    const fixture = await createOutgoingWebhook(page, "live", {
      events: [
        "Form submitted (form.submitted)",
        "Object created (object.created)",
        "Object updated (object.updated)",
      ],
      objectTypes: ["om.contact"],
      batching: false,
    });
    fixtures.push(fixture);
    const email = `e2e-${Date.now().toString(36)}@example.com`;

    // A new visitor (no cookies) submits the Contact Us form
    const context = await browser.newContext();
    try {
      const live = await context.newPage();
      await live.goto("/contacts");
      await live.getByRole("textbox", { name: "First name" }).fill("E2E");
      await live.getByRole("textbox", { name: "Last name" }).fill("Webhooks");
      await live
        .getByRole("textbox", { name: "Email", exact: true })
        .fill(email);
      await live.getByRole("textbox", { name: "Message" }).fill("Hello");
      await live.getByRole("button", { name: "Submit" }).first().click();
      await expect(live.getByText("Thanks!")).toBeVisible();
    } finally {
      await context.close();
    }

    const requests = await receiver.waitForRequests(
      fixture.endpoint,
      (r) =>
        allPayloads(r).some((p) => p.type === "form.submitted") &&
        allPayloads(r).some(
          (p) =>
            p.type.startsWith("object.") &&
            (p.data.fields as Record<string, unknown>).ContactEmail === email,
        ),
      60_000,
    );
    expect(requests.every((r) => r.signature.valid === true)).toBe(true);
    const events = allPayloads(requests);

    const form = events.find((p) => p.type === "form.submitted");
    expect(form?.data).toMatchObject({
      form: "DancingGoatContactUs",
      channel: "DancingGoatPages",
    });
    expect(form?.data.fields).toMatchObject({
      UserEmail: email,
      UserFirstName: "E2E",
    });

    // Only the subscribed object type, with field data and no secret-looking columns
    const objects = events.filter((p) => p.type.startsWith("object."));
    expect(objects.every((p) => p.data.objectType === "om.contact")).toBe(true);
    const contact = objects.find(
      (p) => (p.data.fields as Record<string, unknown>).ContactEmail === email,
    );
    expect(contact?.data.guid).toEqual(expect.any(String));
    expect(
      Object.keys(contact?.data.fields as object).some((k) =>
        /password|secret|hash|token/i.test(k),
      ),
    ).toBe(false);
  });

  test("publishing a reusable content item raises content events filtered by content type", async ({
    page,
  }) => {
    const testimonials = await createOutgoingWebhook(page, "content", {
      events: [
        "Content item published (content.published)",
        "Content item deleted (content.deleted)",
      ],
      contentTypes: ["Testimonial (DancingGoat.Testimonial)"],
      batching: false,
    });
    fixtures.push(testimonials);
    const events = await createOutgoingWebhook(page, "content-other", {
      events: ["Content item published (content.published)"],
      contentTypes: ["Event (DancingGoat.Event)"],
      batching: false,
    });
    fixtures.push(events);
    const name = `E2E webhook testimonial ${Date.now().toString(36)}`;

    await createAndPublishTestimonial(page, name);
    try {
      const requests = await receiver.waitForRequests(
        testimonials.endpoint,
        (r) => allPayloads(r).some((p) => p.type === "content.published"),
        60_000,
      );
      const published = allPayloads(requests).find(
        (p) => p.type === "content.published",
      );
      expect(published?.data).toMatchObject({
        name: expect.any(String),
        displayName: name,
        contentType: "DancingGoat.Testimonial",
        language: "en",
        isFirstTimePublished: true,
      });
      expect(requests[0].signature.valid).toBe(true);
    } finally {
      await deleteTestimonial(page, name);
    }

    // Deleting it raises content.deleted
    await receiver.waitForRequests(
      testimonials.endpoint,
      (r) => allPayloads(r).some((p) => p.type === "content.deleted"),
      60_000,
    );

    // The webhook filtered to another content type got nothing
    expect(await receiver.requests(events.endpoint)).toHaveLength(0);
  });
});

async function createAndPublishTestimonial(
  page: Page,
  name: string,
): Promise<void> {
  await page.goto(`${contentHubList}/create`);
  // 32.0 label: "*Content item name" (no space after the asterisk)
  await page.getByRole("textbox", { name: /Content item name/ }).fill(name);
  await page.getByRole("button", { name: "Testimonial", exact: true }).click();
  await page.getByRole("button", { name: "Continue" }).click();
  await page.getByTestId("TestimonialQuote").fill("Sent by a webhook test.");
  await page.getByTestId("TestimonialAuthor").fill("E2E");
  await page.getByTestId("content-item-menu-split-button-publish").click();
  // Publish dialog: "Publish now" is preselected
  await page.getByTestId("submit-form-button").click();
  await expect(
    page.getByText("The content item has been published."),
  ).toBeVisible({ timeout: 30_000 });
}

// Recycle bin, then permanent delete
async function deleteTestimonial(page: Page, name: string): Promise<void> {
  await page.goto(contentHubList);
  const row = page.getByRole("row").filter({ hasText: name });
  await row.getByTestId("button-Move to recycle bin").click();
  await page
    .getByRole("dialog")
    .getByRole("button", { name: "Move to recycle bin" })
    .click();
  await expect(
    page.getByText("The selected item was moved to the recycle bin."),
  ).toBeVisible();

  await page.goto(`${adminBaseUrl}/recycle-bin/list`);
  const deleted = page.getByRole("row").filter({ hasText: name });
  await deleted.getByTestId("button-Delete permanently").click();
  await page
    .getByRole("dialog")
    .getByRole("button", { name: /delete/i })
    .last()
    .click();
  await expect(deleted).toHaveCount(0);
}
