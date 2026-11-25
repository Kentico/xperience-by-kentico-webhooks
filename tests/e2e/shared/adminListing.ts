import { expect, type Page, type Response } from "@playwright/test";

// Listing pages of the administration load their rows with a POST to /admin/api/cmd (also after a search).
const isListingCommand = (response: Response): boolean =>
  response.request().method() === "POST" &&
  new URL(response.url()).pathname.endsWith("/admin/api/cmd");

/**
 * Opens an administration listing and searches it. Waits for the first data load before typing (a search typed
 * earlier is reset) and for the search results, so a following row count is not read from stale or empty data.
 */
export async function searchListing(
  page: Page,
  url: string,
  text: string,
): Promise<void> {
  const loaded = page.waitForResponse(isListingCommand, { timeout: 30_000 });
  await page.goto(url);
  await loaded;

  const search = page.getByRole("textbox", { name: "Search" });
  await expect(search).toBeVisible({ timeout: 30_000 });
  const searched = page.waitForResponse(isListingCommand, { timeout: 30_000 });
  await search.fill(text);
  await search.press("Enter");
  await searched;
  await expect(search).toHaveValue(text);
}

/** Empty state of a listing: no rows at all, or no rows matching the search. */
export const listingEmptyState = (page: Page) =>
  page
    .getByText("There are no records to display")
    .or(page.getByText("We couldn't find any matches"));
