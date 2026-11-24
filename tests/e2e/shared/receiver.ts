import { receiverBaseUrl } from "./config";

// Typed client for the external system simulator (examples/WebhookReceiver, see its README).
// Receiver side: configure /endpoints/{name}, point an outgoing webhook at hookUrl(name),
// then read what arrived. Sender side: send() signs and posts an incoming webhook to Xperience.

export interface EndpointConfig {
  /** `whsec_<base64>`; without it requests are recorded with `signature.checked === false`. */
  secret?: string;
  /** The next n requests get `failStatus`. */
  failNext?: number;
  failStatus?: number;
  delayMs?: number;
  responseStatus?: number;
  responseBody?: string;
}

export interface StoredEndpointConfig extends Required<
  Omit<EndpointConfig, "secret" | "responseBody">
> {
  name: string;
  secret: string | null;
  responseBody: string | null;
  updatedAt: string;
}

export interface SignatureCheck {
  checked: boolean;
  /** null when not checked (no secret configured). */
  valid: boolean | null;
  reason: string;
}

export interface RecordedRequest {
  /** Sortable: arrival order. */
  id: string;
  endpoint: string;
  receivedAt: string;
  method: string;
  path: string;
  query: string;
  /** Lowercase header names. */
  headers: Record<string, string>;
  bodyBase64: string;
  /** null when the body is not valid UTF-8. */
  bodyText: string | null;
  bodyLength: number;
  webhookId: string | null;
  /** An earlier request on this endpoint had the same webhook-id (includes retries). */
  duplicate: boolean;
  signature: SignatureCheck;
  response: { status: number; body: string; delayMs: number };
}

export interface SendRequest {
  url: string;
  method?: string;
  /** Signs with Standard Webhooks headers (webhook-id, webhook-timestamp, webhook-signature). */
  secret?: string;
  apiKey?: string;
  /** Default `X-Api-Key`. */
  apiKeyHeader?: string;
  /** JSON body; `rawBody` wins when both are set. */
  payload?: unknown;
  rawBody?: string;
  /** Default `application/json`. */
  contentType?: string;
  /** Default: a new `msg_...` id. */
  messageId?: string;
  /** Unix seconds; default now. */
  timestamp?: number;
  /** Sent instead of the computed signature (negative tests). */
  signature?: string;
  headers?: Record<string, string>;
}

export interface SendResult {
  id: string;
  sentAt: string;
  messageId: string;
  request: {
    url: string;
    method: string;
    headers: Record<string, string>;
    bodyText: string | null;
  };
  /** 0 when no response arrived (see `error`). */
  status: number;
  headers: Record<string, string>;
  body: string;
  durationMs: number;
  error: string | null;
}

export interface BatchSendRequest extends SendRequest {
  count: number;
  parallelism?: number;
}

export interface BatchSendResult {
  count: number;
  /** Status code (as a string, "0" for no response) to number of responses. */
  statusCounts: Record<string, number>;
  errors: number;
  durationMs: number;
}

async function call<T>(
  method: string,
  path: string,
  body?: unknown,
): Promise<T | undefined> {
  const response = await fetch(`${receiverBaseUrl}${path}`, {
    method,
    headers:
      body === undefined ? undefined : { "Content-Type": "application/json" },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  // Missing endpoint config: GET returns nothing, DELETE has nothing to do
  if (response.status === 404 && (method === "GET" || method === "DELETE")) {
    return undefined;
  }
  if (!response.ok) {
    throw new Error(
      `Receiver ${method} ${path} returned ${response.status}: ${await response.text()}`,
    );
  }
  return response.status === 204 ? undefined : ((await response.json()) as T);
}

async function callRequired<T>(
  method: string,
  path: string,
  body?: unknown,
): Promise<T> {
  const result = await call<T>(method, path, body);
  if (result === undefined) {
    throw new Error(`Receiver ${method} ${path} returned no body`);
  }
  return result;
}

const named = (prefix: string, name: string) =>
  `/${prefix}/${encodeURIComponent(name)}`;

/** URL an outgoing webhook targets so the receiver records it. */
export const hookUrl = (name: string): string =>
  `${receiverBaseUrl}${named("hooks", name)}`;

/** A unique endpoint name, so parallel tests do not share recordings. */
export const uniqueEndpointName = (prefix = "test"): string =>
  `${prefix}-${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 8)}`;

/** A random `whsec_` secret (24 bytes). */
export function newSecret(): string {
  const bytes = crypto.getRandomValues(new Uint8Array(24));
  return `whsec_${Buffer.from(bytes).toString("base64")}`;
}

export const receiver = {
  health: () => callRequired<{ status: string }>("GET", "/health"),

  putEndpoint: (name: string, config: EndpointConfig = {}) =>
    callRequired<StoredEndpointConfig>("PUT", named("endpoints", name), config),

  getEndpoint: (name: string) =>
    call<StoredEndpointConfig>("GET", named("endpoints", name)),

  deleteEndpoint: async (name: string): Promise<void> => {
    await call("DELETE", named("endpoints", name));
  },

  /** Requests recorded on /hooks/{name} in arrival order, optionally only those after `since` (an id). */
  requests: async (name: string, since?: string) =>
    (await call<RecordedRequest[]>(
      "GET",
      `${named("hooks", name)}/requests${since ? `?since=${encodeURIComponent(since)}` : ""}`,
    )) ?? [],

  clearRequests: async (name: string): Promise<void> => {
    await call("DELETE", `${named("hooks", name)}/requests`);
  },

  /** Polls until `predicate` accepts the recorded requests; returns them. */
  waitForRequests: async (
    name: string,
    predicate: (requests: RecordedRequest[]) => boolean = (requests) =>
      requests.length > 0,
    timeoutMs = 30_000,
    intervalMs = 250,
  ): Promise<RecordedRequest[]> => {
    const deadline = Date.now() + timeoutMs;
    let requests = await receiver.requests(name);
    while (!predicate(requests)) {
      if (Date.now() > deadline) {
        throw new Error(
          `Timed out after ${timeoutMs} ms waiting for requests on "${name}"; ${requests.length} recorded: ${JSON.stringify(
            requests.map((r) => ({
              id: r.id,
              webhookId: r.webhookId,
              status: r.response.status,
              signature: r.signature,
            })),
          )}`,
        );
      }
      await new Promise((resolve) => setTimeout(resolve, intervalMs));
      requests = await receiver.requests(name);
    }
    return requests;
  },

  send: (request: SendRequest) =>
    callRequired<SendResult>("POST", "/send", request),

  sendBatch: (request: BatchSendRequest) =>
    callRequired<BatchSendResult>("POST", "/send/batch", request),

  /** Messages sent by send/sendBatch in order, optionally only those after `since` (an id). */
  sent: async (since?: string) =>
    (await call<SendResult[]>(
      "GET",
      `/sent${since ? `?since=${encodeURIComponent(since)}` : ""}`,
    )) ?? [],

  clearSent: async (): Promise<void> => {
    await call("DELETE", "/sent");
  },
};
