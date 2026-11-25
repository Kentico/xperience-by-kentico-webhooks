/**
 * Admin root (for example `/admin`, plus any app path base): the part of the current location before the
 * application's `/webhooks/` segment. The admin path prefix has no public server API, so it is read from the browser.
 */
export function adminRoot(
  locationPath: string = window.location.pathname,
): string {
  const index = locationPath.toLowerCase().indexOf("/webhooks/");
  return index < 0 ? "/admin" : locationPath.slice(0, index);
}

/**
 * Link to an admin page path from the server (relative to the admin root, for example `/webhooks/outgoing/1/general`).
 */
export function adminHref(
  adminPath: string | null | undefined,
): string | undefined {
  if (!adminPath) {
    return undefined;
  }
  return `${adminRoot()}${adminPath.startsWith("/") ? adminPath : `/${adminPath}`}`;
}
