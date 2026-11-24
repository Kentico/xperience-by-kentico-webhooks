import { usePageCommandProvider } from "@kentico/xperience-admin-base";
import {
  Button,
  ButtonColor,
  ButtonSize,
  Callout,
  CalloutPlacementType,
  CalloutType,
  Card,
  InfoCard,
  MenuItem,
  NameToggleButtons,
  Select,
  Spinner,
  TextWithLabel,
} from "@kentico/xperience-admin-components";
import { useCallback, useRef, useState } from "react";

import {
  AdminLink,
  gridStyle,
  Note,
  pageStyle,
  SimpleTable,
  spacing,
} from "../shared/ui";
import { CallsChart, type CallsSeries } from "./CallsChart";

/** Mirrors WebhookDashboardWebhookRow (Operations/WebhookDashboardService.cs). */
interface WebhookRow {
  readonly key: string;
  readonly name: string;
  readonly direction: string;
  readonly calls: number;
  readonly failures: number;
  readonly lastCall?: string | null;
  readonly path?: string | null;
}

interface BlockedWebhook {
  readonly name: string;
  readonly path: string;
  readonly callLogPath?: string | null;
  readonly blockedDeliveryId: number;
}

interface Option {
  readonly key: string;
  readonly name: string;
}

interface Transport {
  readonly configured: string;
  readonly effective: string;
  readonly reason: string;
  readonly isAutoFallback: boolean;
  readonly environment: string;
  readonly senderEnabled: boolean;
  readonly workerEnabled: boolean;
  readonly endpointMapped: boolean;
}

interface Queues {
  readonly pendingDeliveries: number;
  readonly heldDeliveries: number;
  readonly outboxMessages?: number | null;
  readonly outboxDeadLetters?: number | null;
  readonly inboxMessages?: number | null;
  readonly inboxDeadLetters?: number | null;
}

/** Mirrors WebhookDashboardData. */
interface DashboardData {
  readonly range: "day" | "week";
  readonly webhook?: string | null;
  readonly series: CallsSeries;
  readonly totalCalls: number;
  readonly totalFailures: number;
  readonly webhooks: readonly WebhookRow[];
  readonly blocked: readonly BlockedWebhook[];
  readonly disabledHere: number;
  readonly webhookOptions: readonly Option[];
  readonly transport: Transport;
  readonly queues: Queues;
  readonly updatedAt: string;
}

/** Mirrors WebhooksDashboardClientProperties. */
interface DashboardTemplateProps {
  readonly data: DashboardData;
  readonly canReplay: boolean;
  readonly deadLetterReplayAvailable: boolean;
}

/** Mirrors WebhookDashboardFilter (Range: 0 = Day, 1 = Week). */
interface DashboardFilter {
  readonly range: number;
  readonly webhook: string | null;
}

const ALL = "all";

const rangeItems = [
  { id: "day", label: "Last 24 hours" },
  { id: "week", label: "Last 7 days" },
];

const count = (value: number | null | undefined): string =>
  value === null || value === undefined ? "n/a" : value.toLocaleString();

const yesNo = (value: boolean): string => (value ? "Yes" : "No");

/*
 * Dashboard (application landing page): calls and failures over time, calls per webhook, Blocked webhooks, pending
 * deliveries, queue counts, and the transport in use. Server side: UIPages/Dashboard/WebhooksDashboardPage.cs.
 */
export const DashboardTemplate = (props: DashboardTemplateProps) => {
  const { executeCommand } = usePageCommandProvider();
  const [data, setData] = useState<DashboardData>(props.data);
  const [loading, setLoading] = useState(false);
  const requestId = useRef(0);

  const filterOf = (range: string, webhook: string | null | undefined) =>
    ({
      range: range === "week" ? 1 : 0,
      webhook: webhook ?? null,
    }) satisfies DashboardFilter;

  const run = useCallback(
    async (command: string, filter: DashboardFilter) => {
      const id = ++requestId.current;
      setLoading(true);
      try {
        const result = await executeCommand<DashboardData, DashboardFilter>(
          command,
          filter,
        );
        if (result && id === requestId.current) {
          setData(result);
        }
      } finally {
        if (id === requestId.current) {
          setLoading(false);
        }
      }
    },
    [executeCommand],
  );

  const { transport, queues } = data;
  const deadLetters =
    (queues.outboxDeadLetters ?? 0) + (queues.inboxDeadLetters ?? 0);
  const failureRate =
    data.totalCalls === 0
      ? "No calls"
      : `${((data.totalFailures / data.totalCalls) * 100).toFixed(1)} % of calls`;
  const period = data.range === "week" ? "last 7 days" : "last 24 hours";

  return (
    <div style={pageStyle} data-testid="webhooks-dashboard">
      <div
        style={{
          display: "flex",
          flexWrap: "wrap",
          alignItems: "flex-end",
          gap: spacing.l,
        }}
      >
        <NameToggleButtons
          items={rangeItems}
          selectedItemId={data.range}
          onChange={(id) => void run("LOAD", filterOf(id, data.webhook))}
        />
        <div style={{ minWidth: 280 }} data-testid="webhooks-dashboard-webhook">
          <Select
            label="Webhook"
            value={data.webhook ?? ALL}
            onChange={(value) =>
              void run(
                "LOAD",
                filterOf(data.range, value === ALL ? null : (value ?? null)),
              )
            }
          >
            <MenuItem primaryLabel="All webhooks" value={ALL} />
            {data.webhookOptions.map((option) => (
              <MenuItem
                key={option.key}
                primaryLabel={option.name}
                value={option.key}
              />
            ))}
          </Select>
        </div>
        <Button
          label="Refresh"
          icon="xp-rotate-right"
          size={ButtonSize.S}
          color={ButtonColor.Secondary}
          inProgress={loading}
          onClick={() => void run("LOAD", filterOf(data.range, data.webhook))}
        />
        {loading && <Spinner />}
        <span style={{ marginLeft: "auto" }}>
          <Note>
            Updated {new Date(data.updatedAt).toLocaleTimeString()} ·
            Environment {transport.environment}
          </Note>
        </span>
      </div>

      {transport.isAutoFallback && (
        <Callout
          type={CalloutType.FriendlyWarning}
          placement={CalloutPlacementType.OnDesk}
          headline="Auto transport fell back to the database"
        >
          {transport.reason} Configure an Azure storage account (CMSAzure keys)
          to use Azure Storage Queues, or set the transport to Database to
          silence this note.
        </Callout>
      )}
      {!transport.endpointMapped && (
        <Callout
          type={CalloutType.FriendlyWarning}
          placement={CalloutPlacementType.OnDesk}
          headline="Incoming endpoint not mapped"
        >
          Call app.MapKenticoLabsWebhooks() in Program.cs; until then incoming
          webhooks answer 404.
        </Callout>
      )}
      {data.disabledHere > 0 && (
        <Callout
          type={CalloutType.QuickTip}
          placement={CalloutPlacementType.OnDesk}
          headline={`${data.disabledHere} webhooks are disabled in this environment`}
        >
          They were enabled in another environment (for example restored through
          CI/CD). Nothing is sent or accepted until an administrator enables
          them here from the webhook listings.
        </Callout>
      )}

      <div style={gridStyle(170)} data-testid="webhooks-dashboard-kpis">
        <InfoCard
          caption="Calls"
          tooltip="Outgoing attempts and incoming calls in the call log."
          text={data.totalCalls.toLocaleString()}
          details={period}
        />
        <InfoCard
          caption="Failures"
          tooltip="Failed or rejected calls."
          text={data.totalFailures.toLocaleString()}
          details={failureRate}
        />
        <InfoCard
          caption="Blocked webhooks"
          tooltip="Outgoing webhooks paused after a delivery failed its last attempt."
          text={data.blocked.length.toLocaleString()}
          details={data.blocked.length === 0 ? "All sending" : "Replay or skip"}
        />
        <InfoCard
          caption="Pending deliveries"
          tooltip="Outgoing deliveries waiting to be sent or retried."
          text={queues.pendingDeliveries.toLocaleString()}
          details={`${queues.heldDeliveries.toLocaleString()} held by blocked webhooks`}
        />
        <InfoCard
          caption="Dead letters"
          tooltip="Messages that gave up: outgoing deliveries that blocked their webhook, and queued incoming calls."
          text={deadLetters.toLocaleString()}
          details={`${count(queues.outboxDeadLetters)} outgoing, ${count(queues.inboxDeadLetters)} incoming`}
        />
      </div>

      <Card headline="Calls and failures">
        {data.totalCalls === 0 ? (
          <Note>No calls in the {period}.</Note>
        ) : (
          <CallsChart
            series={data.series}
            ariaLabel={`Calls and failures, ${period}`}
          />
        )}
      </Card>

      <div style={gridStyle(380)}>
        <Card headline="Blocked webhooks">
          <div data-testid="webhooks-dashboard-blocked">
            {data.blocked.length === 0 ? (
              <Note>No webhook is blocked.</Note>
            ) : (
              <SimpleTable
                rows={data.blocked}
                rowKey={(row) => row.path}
                columns={[
                  {
                    header: "Webhook",
                    cell: (row) => (
                      <AdminLink path={row.path} text={row.name} />
                    ),
                  },
                  {
                    header: "Failed delivery",
                    cell: (row) =>
                      row.callLogPath ? (
                        <AdminLink
                          path={row.callLogPath}
                          text={`Delivery ${row.blockedDeliveryId}: replay or skip`}
                        />
                      ) : (
                        `Delivery ${row.blockedDeliveryId}`
                      ),
                  },
                ]}
              />
            )}
          </div>
        </Card>

        <Card headline="Transport and queues">
          <div
            style={{ display: "flex", flexDirection: "column", gap: spacing.m }}
            data-testid="webhooks-dashboard-transport"
          >
            <TextWithLabel
              label="Transport"
              value={
                transport.configured === transport.effective
                  ? transport.effective
                  : `${transport.effective} (configured: ${transport.configured})`
              }
            />
            <Note>{transport.reason}</Note>
            <div style={gridStyle(150)}>
              <TextWithLabel
                label="Outbox messages"
                value={count(queues.outboxMessages)}
              />
              <TextWithLabel
                label="Inbox messages"
                value={count(queues.inboxMessages)}
              />
              <TextWithLabel
                label="Sender on this instance"
                value={yesNo(transport.senderEnabled)}
              />
              <TextWithLabel
                label="Incoming worker on this instance"
                value={yesNo(transport.workerEnabled)}
              />
            </div>
            {props.deadLetterReplayAvailable && (
              <div>
                <Button
                  label="Replay incoming dead letters"
                  icon="xp-rotate-right"
                  size={ButtonSize.S}
                  color={ButtonColor.Secondary}
                  disabled={!props.canReplay || !queues.inboxDeadLetters}
                  title={
                    props.canReplay
                      ? undefined
                      : "Needs the Replay deliveries permission."
                  }
                  onClick={() =>
                    void run(
                      "REPLAY_DEAD_LETTERS",
                      filterOf(data.range, data.webhook),
                    )
                  }
                />
              </div>
            )}
          </div>
        </Card>
      </div>

      <Card headline={`Calls by webhook (${period})`}>
        {data.webhooks.length === 0 ? (
          <Note>No calls in the {period}.</Note>
        ) : (
          <SimpleTable
            testId="webhooks-dashboard-by-webhook"
            rows={data.webhooks}
            rowKey={(row) => row.key}
            columns={[
              {
                header: "Webhook",
                cell: (row) =>
                  row.path ? (
                    <AdminLink path={row.path} text={row.name} />
                  ) : (
                    row.name
                  ),
              },
              { header: "Direction", cell: (row) => row.direction },
              {
                header: "Calls",
                align: "right",
                cell: (row) => row.calls.toLocaleString(),
              },
              {
                header: "Failures",
                align: "right",
                cell: (row) => row.failures.toLocaleString(),
              },
              { header: "Last call", cell: (row) => row.lastCall ?? "" },
            ]}
          />
        )}
      </Card>
    </div>
  );
};
