import * as am5 from "@amcharts/amcharts5";
import * as am5xy from "@amcharts/amcharts5/xy";
import { Colors } from "@kentico/xperience-admin-components";
import { memo, useId, useLayoutEffect, useMemo } from "react";
import {
  createChartRoot,
  getChartTokens,
  resolveToken,
} from "../shared/chartTheme";

export interface CallsSeries {
  readonly labels: readonly string[];
  readonly succeeded: readonly number[];
  readonly failed: readonly number[];
  readonly other: readonly number[];
}

interface CallsChartProps {
  readonly series: CallsSeries;
  readonly ariaLabel: string;
}

// Fixed colors per status group, so succeeded and failed calls keep their meaning (Simple Stats uses fixed colors
// for event log severities the same way).
const groups = [
  {
    key: "succeeded",
    name: "Succeeded",
    color: Colors.SuccessIcon,
    fallback: "#2b7a3d",
  },
  {
    key: "failed",
    name: "Failed or rejected",
    color: Colors.AlertIcon,
    fallback: "#c51f2a",
  },
  {
    key: "other",
    name: "Duplicate or rate limited",
    color: Colors.IconLowEmphasis,
    fallback: "#8c8c8c",
  },
] as const;

type ChartRow = Record<string, string | number>;

/**
 * Stacked column chart (amCharts 5) of calls per period: succeeded, failed or rejected, duplicate or rate limited.
 * The root is created in useLayoutEffect and disposed on unmount or data change.
 */
export const CallsChart = memo(function CallsChart({
  series,
  ariaLabel,
}: CallsChartProps) {
  const chartId = `webhooks-chart-${useId().replace(/:/g, "")}`;

  const data = useMemo<ChartRow[]>(
    () =>
      series.labels.map((label, index) => ({
        category: label,
        succeeded: series.succeeded[index] ?? 0,
        failed: series.failed[index] ?? 0,
        other: series.other[index] ?? 0,
      })),
    [series],
  );

  useLayoutEffect(() => {
    const root = createChartRoot(chartId);
    root.numberFormatter.set("numberFormat", "#,###");
    const tokens = getChartTokens(root.dom);

    const chart = root.container.children.push(
      am5xy.XYChart.new(root, {
        panX: false,
        panY: false,
        wheelX: "none",
        wheelY: "none",
        layout: root.verticalLayout,
        paddingLeft: 0,
        paddingRight: 0,
      }),
    );
    chart.zoomOutButton.set("forceHidden", true);

    const xRenderer = am5xy.AxisRendererX.new(root, {
      minGridDistance: 40,
      cellStartLocation: 0.1,
      cellEndLocation: 0.9,
    });
    xRenderer.labels.template.setAll({ fill: tokens.textLow, fontSize: 12 });
    xRenderer.grid.template.set("visible", false);
    const xAxis = chart.xAxes.push(
      am5xy.CategoryAxis.new(root, {
        categoryField: "category",
        renderer: xRenderer,
      }),
    );
    xAxis.data.setAll(data);

    const yRenderer = am5xy.AxisRendererY.new(root, { minGridDistance: 40 });
    yRenderer.labels.template.setAll({ fill: tokens.textLow, fontSize: 12 });
    yRenderer.grid.template.setAll({ stroke: tokens.grid, strokeOpacity: 1 });
    const yAxis = chart.yAxes.push(
      am5xy.ValueAxis.new(root, {
        min: 0,
        maxPrecision: 0,
        extraMax: 0.05,
        renderer: yRenderer,
      }),
    );

    for (const group of groups) {
      const tooltip = am5.Tooltip.new(root, {
        labelText: "[bold]{name}[/]\n{categoryX}: {valueY}",
        getFillFromSprite: false,
        autoTextColor: false,
      });
      tooltip.get("background")?.setAll({
        fill: tokens.tooltip,
        stroke: tokens.tooltip,
      });
      tooltip.label.set("fill", tokens.tooltipText);

      const color = am5.color(
        resolveToken(group.color, root.dom) ?? group.fallback,
      );
      const columns = chart.series.push(
        am5xy.ColumnSeries.new(root, {
          name: group.name,
          xAxis,
          yAxis,
          stacked: true,
          categoryXField: "category",
          valueYField: group.key,
          fill: color,
          stroke: color,
          tooltip,
        }),
      );
      columns.columns.template.setAll({
        tooltipText: "[bold]{name}[/]\n{categoryX}: {valueY}",
        width: am5.percent(90),
        strokeOpacity: 0,
      });
      columns.data.setAll(data);
      void columns.appear(600);
    }

    const legend = chart.children.push(
      am5.Legend.new(root, {
        centerX: am5.percent(50),
        x: am5.percent(50),
        marginTop: 16,
        layout: root.gridLayout,
      }),
    );
    legend.labels.template.setAll({ fill: tokens.text, fontSize: 13 });
    legend.valueLabels.template.set("forceHidden", true);
    legend.data.setAll(chart.series.values);

    void chart.appear(600, 100);

    return () => {
      root.dispose();
    };
  }, [chartId, data]);

  return (
    <div
      id={chartId}
      role="img"
      aria-label={ariaLabel}
      data-testid="webhooks-calls-chart"
      style={{ width: "100%", height: 320 }}
    />
  );
});
