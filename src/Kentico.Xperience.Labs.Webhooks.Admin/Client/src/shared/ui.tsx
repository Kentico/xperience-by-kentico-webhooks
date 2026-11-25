import {
  Colors,
  Link,
  type IconName,
  SimpleStatusTableCellComponent,
} from "@kentico/xperience-admin-components";
import type { CSSProperties, ReactNode } from "react";
import { adminHref } from "./adminLinks";

// Small layout pieces shared by the custom pages. Colors come from the admin's color tokens (Colors enum, CSS
// variables defined by the admin at runtime); spacing values match the design system's tokens.css.

export const spacing = {
  xs: 4,
  s: 8,
  m: 12,
  l: 16,
  xl: 24,
  xxl: 32,
} as const;

/** Page body: padding like Simple Stats' report pages, so cards keep off the page scrollbar. */
export const pageStyle: CSSProperties = {
  display: "flex",
  flexDirection: "column",
  gap: spacing.xl,
  paddingTop: spacing.s,
  paddingRight: spacing.xl,
  paddingBottom: spacing.xxl,
};

/** Responsive grid of equal columns at least `min` pixels wide. */
export const gridStyle = (min: number): CSSProperties => ({
  display: "grid",
  gridTemplateColumns: `repeat(auto-fit, minmax(${min}px, 1fr))`,
  gap: spacing.l,
});

const cellStyle: CSSProperties = {
  textAlign: "left",
  padding: `${spacing.s}px ${spacing.m}px`,
  borderBottom: `1px solid ${Colors.DividerDefault}`,
  verticalAlign: "top",
  color: Colors.TextDefaultOnLight,
  fontSize: 14,
  lineHeight: "20px",
};

export interface SimpleTableColumn<T> {
  readonly header: string;
  readonly cell: (row: T) => ReactNode;
  readonly align?: "left" | "right";
  readonly width?: number | string;
}

/** A plain table in admin colors for small read-only lists. */
export function SimpleTable<T>({
  columns,
  rows,
  rowKey,
  testId,
}: {
  readonly columns: readonly SimpleTableColumn<T>[];
  readonly rows: readonly T[];
  readonly rowKey: (row: T) => string;
  readonly testId?: string;
}) {
  return (
    <table
      data-testid={testId}
      style={{ width: "100%", borderCollapse: "collapse" }}
    >
      <thead>
        <tr>
          {columns.map((column) => (
            <th
              key={column.header}
              style={{
                ...cellStyle,
                textAlign: column.align ?? "left",
                width: column.width,
                color: Colors.TextLowEmphasis,
                fontWeight: 500,
              }}
            >
              {column.header}
            </th>
          ))}
        </tr>
      </thead>
      <tbody>
        {rows.map((row) => (
          <tr key={rowKey(row)}>
            {columns.map((column) => (
              <td
                key={column.header}
                style={{ ...cellStyle, textAlign: column.align ?? "left" }}
              >
                {column.cell(row)}
              </td>
            ))}
          </tr>
        ))}
      </tbody>
    </table>
  );
}

/** Preformatted text (bodies, curl commands) in a bordered, scrollable box. */
export const Pre = ({
  children,
  testId,
}: {
  readonly children: ReactNode;
  readonly testId?: string;
}) => (
  <pre
    data-testid={testId}
    style={{
      margin: 0,
      padding: spacing.m,
      maxHeight: 360,
      overflow: "auto",
      whiteSpace: "pre-wrap",
      wordBreak: "break-all",
      fontFamily: "ui-monospace, SFMono-Regular, Consolas, monospace",
      fontSize: 13,
      lineHeight: "18px",
      color: Colors.TextDefaultOnLight,
      background: Colors.BackgroundDesk,
      border: `1px solid ${Colors.BorderDefault}`,
      borderRadius: 8,
    }}
  >
    {children}
  </pre>
);

/** Muted helper text. */
export const Note = ({ children }: { readonly children: ReactNode }) => (
  <span style={{ color: Colors.TextLowEmphasis, fontSize: 13 }}>
    {children}
  </span>
);

interface StatusLook {
  readonly icon: IconName;
  readonly color: keyof typeof Colors;
  readonly label: string;
}

const callStatuses: Readonly<Record<string, StatusLook>> = {
  Succeeded: {
    icon: "xp-check-circle",
    color: "SuccessIcon",
    label: "Succeeded",
  },
  Failed: { icon: "xp-times-circle", color: "AlertIcon", label: "Failed" },
  Rejected: {
    icon: "xp-ban-sign",
    color: "WarningIcon",
    label: "Rejected",
  },
  Duplicate: {
    icon: "xp-doc-copy",
    color: "IconLowEmphasis",
    label: "Duplicate",
  },
  RateLimited: {
    icon: "xp-exclamation-triangle",
    color: "WarningIcon",
    label: "Rate limited",
  },
  Processing: {
    icon: "xp-clock",
    color: "IconLowEmphasis",
    label: "Processing",
  },
};

/** Status of a call (same looks as the listings' status column). */
export const CallStatus = ({ status }: { readonly status: string }) => {
  const look = callStatuses[status] ?? {
    icon: "xp-times-circle",
    color: "AlertIcon",
    label: status,
  };
  return (
    <SimpleStatusTableCellComponent
      iconName={look.icon}
      label={look.label}
      iconColor={look.color}
      labelColor="TextDefaultOnLight"
    />
  );
};

/** Link to an admin page path from the server (relative to the admin root); plain text without a path. */
export const AdminLink = ({
  path,
  text,
}: {
  readonly path: string | null | undefined;
  readonly text: string;
}) => {
  const href = adminHref(path);
  return href ? <Link href={href} text={text} /> : <>{text}</>;
};

/** A label above custom content (TextWithLabel's label, for values that are components). */
export const FieldLabel = ({ children }: { readonly children: ReactNode }) => (
  <div
    style={{
      fontSize: 14,
      lineHeight: "20px",
      color: Colors.TextDefaultOnLight,
      marginBottom: spacing.xs,
    }}
  >
    {children}
  </div>
);
