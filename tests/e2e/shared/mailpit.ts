import { expect } from "@playwright/test";

// Mailpit (local SMTP catcher) API: DancingGoat sends system emails, such as user invitations, to it.
// Locally the machine-wide Mailpit; in CI the mailpit service container.
export const mailpitBaseUrl = (
  process.env.MAILPIT_URL ?? "http://localhost:8025"
).replace(/\/$/, "");

interface MailpitSearchResult {
  readonly messages: readonly { readonly ID: string }[];
}

interface MailpitMessage {
  readonly HTML: string;
  readonly Text: string;
}

// Waits for the newest email to an address (and with a subject containing `subject`, when given) and returns its HTML body.
export async function waitForEmailHtml(
  to: string,
  timeoutMs = 60_000,
  subject?: string,
): Promise<string> {
  let id: string | undefined;
  await expect
    .poll(
      async () => {
        const response = await fetch(
          `${mailpitBaseUrl}/api/v1/search?query=${encodeURIComponent(`to:"${to}"${subject ? ` subject:"${subject}"` : ""}`)}`,
        );
        const result = (await response.json()) as MailpitSearchResult;
        id = result.messages[0]?.ID;
        return id;
      },
      { timeout: timeoutMs, message: `No email to ${to} in Mailpit.` },
    )
    .toBeTruthy();

  const response = await fetch(`${mailpitBaseUrl}/api/v1/message/${id ?? ""}`);
  return ((await response.json()) as MailpitMessage).HTML;
}
