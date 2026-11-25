import { usePageCommandProvider } from "@kentico/xperience-admin-base";
import {
  Button,
  ButtonColor,
  ButtonSize,
  Callout,
  CalloutPlacementType,
  CalloutType,
  Card,
  Checkbox,
  Input,
  MenuItem,
  Select,
  TextArea,
  TextWithLabel,
} from "@kentico/xperience-admin-components";
import { useState } from "react";
import { CopyableValue } from "../form-components/CopyableValue";
import { useCopyToClipboard } from "../form-components/useCopyToClipboard";
import {
  AdminLink,
  FieldLabel,
  CallStatus,
  gridStyle,
  Note,
  pageStyle,
  Pre,
  spacing,
} from "../shared/ui";

interface OutgoingWebhook {
  readonly id: number;
  readonly name: string;
  readonly targetHost: string;
  readonly enabledHere: boolean;
  readonly blocked: boolean;
}

interface IncomingWebhook {
  readonly id: number;
  readonly name: string;
  readonly authType: string;
}

interface Option {
  readonly value: string;
  readonly label: string;
}

/** Mirrors WebhookTestSendResult (Operations/WebhookTestConsoleService.cs). */
interface SendResult {
  readonly success: boolean;
  readonly messageId: string;
  readonly eventType: string;
  readonly statusCode?: number | null;
  readonly durationMs: number;
  readonly error?: string | null;
  readonly requestUrl?: string | null;
  readonly requestHeaders?: string | null;
  readonly requestBody?: string | null;
  readonly responseBody?: string | null;
  readonly callLogId: number;
  readonly callLogPath?: string | null;
}

/** Mirrors WebhookSignaturePreview. */
interface Preview {
  readonly endpointUrl: string;
  readonly authType: string;
  readonly messageId: string;
  readonly timestamp: number;
  readonly signedContent: string;
  readonly signature?: string | null;
  readonly curl: string;
  readonly note?: string | null;
}

/** Mirrors WebhookTestConsoleClientProperties. */
interface TestConsoleTemplateProps {
  readonly outgoingWebhooks: readonly OutgoingWebhook[];
  readonly incomingWebhooks: readonly IncomingWebhook[];
  readonly eventTypes: readonly Option[];
  readonly canSend: boolean;
  readonly canUseStoredSecret: boolean;
}

const Commands = {
  Send: "SEND",
  Flush: "FLUSH",
  Preview: "PREVIEW",
} as const;

const PING = "webhook.ping";

const defaultBody = JSON.stringify(
  { message: "Hello from the test console" },
  null,
  0,
);

const formatHeaders = (json: string | null | undefined): string => {
  if (!json) {
    return "";
  }
  try {
    const headers = JSON.parse(json) as Record<string, string>;
    return Object.entries(headers)
      .map(([name, value]) => `${name}: ${value}`)
      .join("\n");
  } catch {
    return json;
  }
};

const nowSeconds = (): string => String(Math.floor(Date.now() / 1000));

const SendResultView = ({ result }: { readonly result: SendResult }) => (
  <div
    style={{ display: "flex", flexDirection: "column", gap: spacing.m }}
    data-testid="test-console-send-result"
  >
    <div style={gridStyle(180)}>
      <div>
        <FieldLabel>Result</FieldLabel>
        <CallStatus status={result.success ? "Succeeded" : "Failed"} />
      </div>
      <TextWithLabel
        label="HTTP status"
        value={result.statusCode ? String(result.statusCode) : "—"}
      />
      <TextWithLabel
        label="Duration"
        value={`${result.durationMs.toLocaleString()} ms`}
      />
      <TextWithLabel label="Message ID" value={result.messageId} />
    </div>
    {result.error && <TextWithLabel label="Error" value={result.error} />}
    {result.callLogPath && (
      <AdminLink path={result.callLogPath} text="Open the call log entry" />
    )}
    <TextWithLabel label="Request" value={`POST ${result.requestUrl ?? ""}`} />
    {result.requestHeaders && (
      <Pre testId="test-console-request-headers">
        {formatHeaders(result.requestHeaders)}
      </Pre>
    )}
    {result.requestBody && <Pre>{result.requestBody}</Pre>}
    <FieldLabel>Response body</FieldLabel>
    {result.responseBody ? (
      <Pre testId="test-console-response-body">{result.responseBody}</Pre>
    ) : (
      <Note>No response body.</Note>
    )}
  </div>
);

const PreviewView = ({ preview }: { readonly preview: Preview }) => {
  const { copied, copy } = useCopyToClipboard();
  return (
    <div
      style={{ display: "flex", flexDirection: "column", gap: spacing.m }}
      data-testid="test-console-preview"
    >
      <FieldLabel>Endpoint URL</FieldLabel>
      <CopyableValue
        value={preview.endpointUrl}
        testId="test-console-endpoint"
      />
      {preview.authType === "StandardWebhooks" && (
        <>
          <FieldLabel>Signed content</FieldLabel>
          <Pre testId="test-console-signed-content">
            {preview.signedContent}
          </Pre>
          <FieldLabel>webhook-signature</FieldLabel>
          {preview.signature ? (
            <CopyableValue
              value={preview.signature}
              testId="test-console-signature"
            />
          ) : (
            <Note>Not computed: no secret entered.</Note>
          )}
        </>
      )}
      {preview.note && (
        <Callout
          type={CalloutType.QuickTip}
          placement={CalloutPlacementType.OnPaper}
        >
          {preview.note}
        </Callout>
      )}
      <div style={{ display: "flex", alignItems: "center", gap: spacing.m }}>
        <FieldLabel>curl</FieldLabel>
        <Button
          label={copied ? "Copied" : "Copy"}
          icon={copied ? "xp-check" : "xp-doc-copy"}
          size={ButtonSize.S}
          color={ButtonColor.Secondary}
          onClick={() => void copy(preview.curl)}
        />
      </div>
      <Pre testId="test-console-curl">{preview.curl}</Pre>
      <Note>
        The timestamp must be within the tolerance (5 minutes by default) when
        the request arrives. The message ID is new for each preview; a repeated
        ID is treated as a duplicate.
      </Note>
    </div>
  );
};

/*
 * Test console: send a ping or a sample event to an outgoing target and see the response; flush the delivery buffer;
 * see what an incoming webhook expects. Server side: UIPages/TestConsole/WebhookTestConsolePage.cs.
 */
export const TestConsoleTemplate = (props: TestConsoleTemplateProps) => {
  const { executeCommand } = usePageCommandProvider();

  const [outgoingId, setOutgoingId] = useState<string>(
    props.outgoingWebhooks[0] ? String(props.outgoingWebhooks[0].id) : "",
  );
  const [eventType, setEventType] = useState<string>(PING);
  const [sending, setSending] = useState(false);
  const [flushing, setFlushing] = useState(false);
  const [sendResult, setSendResult] = useState<SendResult | null>(null);

  const [incomingId, setIncomingId] = useState<string>(
    props.incomingWebhooks[0] ? String(props.incomingWebhooks[0].id) : "",
  );
  const [body, setBody] = useState(defaultBody);
  const [timestamp, setTimestamp] = useState(nowSeconds);
  const [secret, setSecret] = useState("");
  const [useStoredSecret, setUseStoredSecret] = useState(false);
  const [previewing, setPreviewing] = useState(false);
  const [preview, setPreview] = useState<Preview | null>(null);

  const selectedOutgoing = props.outgoingWebhooks.find(
    (w) => String(w.id) === outgoingId,
  );
  const selectedIncoming = props.incomingWebhooks.find(
    (w) => String(w.id) === incomingId,
  );

  const send = async () => {
    setSending(true);
    setSendResult(null);
    try {
      const result = await executeCommand<
        SendResult | null,
        { webhookId: number; eventType: string }
      >(Commands.Send, { webhookId: Number(outgoingId), eventType });
      setSendResult(result ?? null);
    } finally {
      setSending(false);
    }
  };

  const flush = async () => {
    setFlushing(true);
    try {
      await executeCommand(Commands.Flush);
    } finally {
      setFlushing(false);
    }
  };

  const showPreview = async () => {
    setPreviewing(true);
    try {
      const parsed = Number(timestamp);
      const result = await executeCommand<
        Preview | null,
        {
          webhookId: number;
          body: string;
          timestamp: number | null;
          secret: string | null;
          useStoredSecret: boolean;
        }
      >(Commands.Preview, {
        webhookId: Number(incomingId),
        body,
        timestamp: Number.isFinite(parsed) && parsed > 0 ? parsed : null,
        secret: secret === "" ? null : secret,
        useStoredSecret,
      });
      setPreview(result ?? null);
    } finally {
      setPreviewing(false);
    }
  };

  return (
    <div style={pageStyle} data-testid="test-console">
      <Card
        headline="Send to an outgoing webhook"
        description="Sends a request now, straight to the target: same transformer, signature, and credentials as deliveries, but outside the queue, so it works for blocked or disabled webhooks and does not change their order. The payload has a top-level test field set to true, so receivers can ignore it."
      >
        {props.outgoingWebhooks.length === 0 ? (
          <Note>There are no outgoing webhooks.</Note>
        ) : (
          <div
            style={{ display: "flex", flexDirection: "column", gap: spacing.l }}
          >
            <div style={gridStyle(260)}>
              <div data-testid="test-console-outgoing-webhook">
                <Select
                  label="Webhook"
                  value={outgoingId}
                  onChange={(value) => {
                    setOutgoingId(value ?? "");
                  }}
                >
                  {props.outgoingWebhooks.map((w) => (
                    <MenuItem
                      key={w.id}
                      value={String(w.id)}
                      primaryLabel={w.name}
                      secondaryLabel={`${w.targetHost}${w.blocked ? " · blocked" : ""}${w.enabledHere ? "" : " · disabled"}`}
                    />
                  ))}
                </Select>
              </div>
              <div data-testid="test-console-event-type">
                <Select
                  label="Event"
                  value={eventType}
                  onChange={(value) => {
                    setEventType(value ?? PING);
                  }}
                >
                  {props.eventTypes.map((option) => (
                    <MenuItem
                      key={option.value}
                      value={option.value}
                      primaryLabel={option.label}
                    />
                  ))}
                </Select>
              </div>
            </div>
            {selectedOutgoing && !selectedOutgoing.enabledHere && (
              <Note>
                This webhook is disabled in this environment; the test request
                is sent anyway.
              </Note>
            )}
            <div style={{ display: "flex", gap: spacing.s, flexWrap: "wrap" }}>
              <Button
                label="Send"
                icon="xp-paper-plane"
                color={ButtonColor.Primary}
                size={ButtonSize.S}
                disabled={!props.canSend || outgoingId === ""}
                inProgress={sending}
                title={
                  props.canSend ? undefined : "Needs the Update permission."
                }
                onClick={() => void send()}
              />
              <Button
                label="Flush delivery buffer now"
                icon="xp-arrow-down-line"
                color={ButtonColor.Secondary}
                size={ButtonSize.S}
                disabled={!props.canSend}
                inProgress={flushing}
                title="Writes buffered events to the database on every instance instead of waiting for the next flush."
                onClick={() => void flush()}
              />
            </div>
            {sendResult && <SendResultView result={sendResult} />}
          </div>
        )}
      </Card>

      <Card
        headline="Call an incoming webhook"
        description="Shows the endpoint, the content a Standard Webhooks signature covers, the signature, and a ready curl command. The stored secret is never shown."
      >
        {props.incomingWebhooks.length === 0 ? (
          <Note>There are no incoming webhooks.</Note>
        ) : (
          <div
            style={{ display: "flex", flexDirection: "column", gap: spacing.l }}
          >
            <div style={gridStyle(260)}>
              <div data-testid="test-console-incoming-webhook">
                <Select
                  label="Webhook"
                  value={incomingId}
                  onChange={(value) => {
                    setIncomingId(value ?? "");
                    setPreview(null);
                  }}
                >
                  {props.incomingWebhooks.map((w) => (
                    <MenuItem
                      key={w.id}
                      value={String(w.id)}
                      primaryLabel={w.name}
                      secondaryLabel={w.authType}
                    />
                  ))}
                </Select>
              </div>
              <div
                style={{
                  display: "flex",
                  alignItems: "flex-end",
                  gap: spacing.s,
                }}
              >
                <Input
                  label="Timestamp (Unix seconds)"
                  value={timestamp}
                  onChange={(event) => {
                    setTimestamp(event.target.value);
                  }}
                />
                <Button
                  label="Now"
                  size={ButtonSize.S}
                  color={ButtonColor.Secondary}
                  onClick={() => {
                    setTimestamp(nowSeconds());
                  }}
                />
              </div>
            </div>
            <TextArea
              label="Body"
              value={body}
              minRows={3}
              maxRows={12}
              onChange={(event) => {
                setBody(event.target.value);
              }}
            />
            {selectedIncoming?.authType !== "API key" && (
              <div style={gridStyle(260)}>
                <Input
                  label="Signing secret (optional)"
                  type="password"
                  value={secret}
                  disabled={useStoredSecret}
                  explanationText="Used once to compute the signature; not stored or logged."
                  onChange={(event) => {
                    setSecret(event.target.value);
                  }}
                />
                {props.canUseStoredSecret && (
                  <Checkbox
                    label="Sign with the stored secret"
                    checked={useStoredSecret}
                    explanationText="The secret stays on the server; only the signature is shown."
                    onChange={(_, checked) => {
                      setUseStoredSecret(checked);
                    }}
                  />
                )}
              </div>
            )}
            <div>
              <Button
                label="Show request"
                icon="xp-magnifier"
                color={ButtonColor.Primary}
                size={ButtonSize.S}
                disabled={incomingId === ""}
                inProgress={previewing}
                onClick={() => void showPreview()}
              />
            </div>
            {preview && <PreviewView preview={preview} />}
          </div>
        )}
      </Card>
    </div>
  );
};
