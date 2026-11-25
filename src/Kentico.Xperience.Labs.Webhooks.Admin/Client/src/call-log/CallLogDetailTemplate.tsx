import { usePageCommandProvider } from "@kentico/xperience-admin-base";
import {
  Button,
  ButtonColor,
  ButtonSize,
  Callout,
  CalloutPlacementType,
  CalloutType,
  Card,
  Headline,
  HeadlineSize,
  TextWithLabel,
} from "@kentico/xperience-admin-components";
import { useState } from "react";
import {
  AdminLink,
  FieldLabel,
  CallStatus,
  gridStyle,
  Note,
  pageStyle,
  Pre,
  SimpleTable,
  spacing,
} from "../shared/ui";

interface Header {
  readonly name: string;
  readonly value: string;
}

/** Mirrors CallLogCall (UIPages/CallLog/CallLogDetailPage.cs). */
interface Call {
  readonly id: number;
  readonly direction: string;
  readonly webhookName: string;
  readonly webhookPath?: string | null;
  readonly status: string;
  readonly httpStatusCode?: number | null;
  readonly durationMs?: number | null;
  readonly attempt?: number | null;
  readonly messageId?: string | null;
  readonly deliveryId?: number | null;
  readonly method?: string | null;
  readonly url?: string | null;
  readonly createdWhen: string;
  readonly error?: string | null;
  readonly detailsKept: boolean;
  readonly requestHeaders: readonly Header[];
  readonly requestBody?: string | null;
  readonly responseHeaders: readonly Header[];
  readonly responseBody?: string | null;
}

/** Mirrors CallLogDelivery. */
interface Delivery {
  readonly id: number;
  readonly status: string;
  readonly attemptCount: number;
  readonly sequenceNumber: number;
  readonly blocksWebhook: boolean;
  readonly canReplay: boolean;
  readonly canSkip: boolean;
}

interface ActionResult {
  readonly success: boolean;
  readonly delivery?: Delivery | null;
}

/** Mirrors CallLogDetailClientProperties. */
interface CallLogDetailTemplateProps {
  readonly call?: Call | null;
  readonly delivery?: Delivery | null;
  readonly incomingReplayAvailable: boolean;
  readonly canReplay: boolean;
}

const Commands = {
  Replay: "REPLAY",
  Skip: "SKIP",
} as const;

const NO_PERMISSION = "Needs the Replay deliveries permission.";

const HeaderTable = ({
  headers,
  testId,
}: {
  readonly headers: readonly Header[];
  readonly testId: string;
}) =>
  headers.length === 0 ? (
    <Note>No headers kept.</Note>
  ) : (
    <SimpleTable
      testId={testId}
      rows={headers}
      rowKey={(header) => header.name}
      columns={[
        { header: "Header", width: "30%", cell: (header) => header.name },
        {
          header: "Value",
          cell: (header) => (
            <span style={{ wordBreak: "break-all" }}>{header.value}</span>
          ),
        },
      ]}
    />
  );

/*
 * One call of the call log: summary, redacted request and response, and replay or skip of its delivery.
 * Server side: UIPages/CallLog/CallLogDetailPage.cs.
 */
export const CallLogDetailTemplate = (props: CallLogDetailTemplateProps) => {
  const { executeCommand } = usePageCommandProvider();
  const [delivery, setDelivery] = useState<Delivery | null | undefined>(
    props.delivery,
  );
  const [busy, setBusy] = useState<string | null>(null);
  const [incomingReplayed, setIncomingReplayed] = useState(false);
  const { call, canReplay } = props;

  if (!call) {
    return (
      <div style={pageStyle}>
        <Callout
          type={CalloutType.FriendlyWarning}
          placement={CalloutPlacementType.OnDesk}
          headline="Call not found"
        >
          The call no longer exists. Calls are deleted after the call log
          retention period.
        </Callout>
      </div>
    );
  }

  const run = async (command: string) => {
    setBusy(command);
    try {
      const result = await executeCommand<ActionResult>(command);
      if (result?.delivery) {
        setDelivery(result.delivery);
      }
      if (result?.success && call.direction === "Incoming") {
        setIncomingReplayed(true);
      }
    } finally {
      setBusy(null);
    }
  };

  const actions = (
    <div style={{ display: "flex", gap: spacing.s, flexWrap: "wrap" }}>
      {delivery && (
        <>
          <Button
            label="Replay delivery"
            icon="xp-rotate-right"
            size={ButtonSize.S}
            color={
              delivery.blocksWebhook
                ? ButtonColor.Primary
                : ButtonColor.Secondary
            }
            disabled={!canReplay || !delivery.canReplay || busy !== null}
            inProgress={busy === Commands.Replay}
            title={canReplay ? undefined : NO_PERMISSION}
            onClick={() => void run(Commands.Replay)}
          />
          <Button
            label="Skip delivery"
            icon="xp-arrow-right"
            size={ButtonSize.S}
            color={ButtonColor.Secondary}
            disabled={!canReplay || !delivery.canSkip || busy !== null}
            inProgress={busy === Commands.Skip}
            title={canReplay ? undefined : NO_PERMISSION}
            onClick={() => void run(Commands.Skip)}
          />
        </>
      )}
      {props.incomingReplayAvailable && (
        <Button
          label="Replay call"
          icon="xp-rotate-right"
          size={ButtonSize.S}
          color={ButtonColor.Primary}
          disabled={!canReplay || incomingReplayed || busy !== null}
          inProgress={busy === Commands.Replay}
          title={canReplay ? undefined : NO_PERMISSION}
          onClick={() => void run(Commands.Replay)}
        />
      )}
    </div>
  );

  return (
    <div style={pageStyle} data-testid="call-log-detail">
      <div
        style={{
          display: "flex",
          alignItems: "center",
          gap: spacing.l,
          flexWrap: "wrap",
        }}
      >
        <Headline size={HeadlineSize.M}>
          {call.direction} call of {call.webhookName}
        </Headline>
        <CallStatus status={call.status} />
      </div>

      {delivery?.blocksWebhook && (
        <Callout
          type={CalloutType.FriendlyWarning}
          placement={CalloutPlacementType.OnDesk}
          headline="This delivery blocks the webhook"
          actionButton={actions}
        >
          It failed its last attempt, so later events of the webhook are held.
          Replay it after fixing the receiving system, or skip it to send the
          held events.
        </Callout>
      )}

      <Card
        headline="Summary"
        footer={delivery?.blocksWebhook ? undefined : actions}
      >
        <div style={gridStyle(220)} data-testid="call-log-summary">
          <TextWithLabel label="When" value={call.createdWhen} />
          <div>
            <FieldLabel>Webhook</FieldLabel>
            <AdminLink path={call.webhookPath} text={call.webhookName} />
          </div>
          <TextWithLabel label="Direction" value={call.direction} />
          <TextWithLabel
            label="HTTP status"
            value={call.httpStatusCode ? String(call.httpStatusCode) : "—"}
          />
          <TextWithLabel
            label="Duration"
            value={
              call.durationMs === null || call.durationMs === undefined
                ? "—"
                : `${call.durationMs.toLocaleString()} ms`
            }
          />
          <TextWithLabel
            label="Attempt"
            value={call.attempt ? String(call.attempt) : "—"}
          />
          <TextWithLabel label="Message ID" value={call.messageId ?? "—"} />
          {delivery && (
            <TextWithLabel
              label="Delivery"
              value={`${delivery.id}: ${delivery.status}, ${delivery.attemptCount} attempts, sequence ${delivery.sequenceNumber}`}
            />
          )}
          <TextWithLabel
            label="Request"
            value={
              call.method || call.url
                ? `${call.method ?? ""} ${call.url ?? ""}`
                : "—"
            }
          />
        </div>
        {call.error && (
          <div style={{ marginTop: spacing.l }}>
            <TextWithLabel label="Error" value={call.error} />
          </div>
        )}
      </Card>

      {!call.detailsKept && (
        <Callout
          type={CalloutType.QuickTip}
          placement={CalloutPlacementType.OnDesk}
        >
          Successful calls keep a summary only. Failed calls keep the redacted
          request and response.
        </Callout>
      )}

      {call.detailsKept && (
        <div style={gridStyle(420)}>
          <Card headline="Request">
            <div
              style={{
                display: "flex",
                flexDirection: "column",
                gap: spacing.m,
              }}
            >
              <HeaderTable
                headers={call.requestHeaders}
                testId="call-log-request-headers"
              />
              {call.requestBody ? (
                <Pre testId="call-log-request-body">{call.requestBody}</Pre>
              ) : (
                <Note>No body.</Note>
              )}
            </div>
          </Card>
          <Card headline="Response">
            <div
              style={{
                display: "flex",
                flexDirection: "column",
                gap: spacing.m,
              }}
            >
              <HeaderTable
                headers={call.responseHeaders}
                testId="call-log-response-headers"
              />
              {call.responseBody ? (
                <Pre testId="call-log-response-body">{call.responseBody}</Pre>
              ) : (
                <Note>No body.</Note>
              )}
            </div>
          </Card>
        </div>
      )}
      <Note>
        Headers and body fields configured as sensitive are shown as [redacted];
        long bodies are truncated.
      </Note>
    </div>
  );
};
