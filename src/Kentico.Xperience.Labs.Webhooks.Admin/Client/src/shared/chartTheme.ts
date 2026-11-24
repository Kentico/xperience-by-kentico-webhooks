import * as am5 from "@amcharts/amcharts5";
import am5ThemesAnimated from "@amcharts/amcharts5/themes/Animated";
import { Colors } from "@kentico/xperience-admin-components";

// amCharts setup shared by the dashboard charts. Follows Simple Stats (Labs) shared/chartTheme.ts and the admin design
// system's Charts/ChartTheme.ts: admin font, colors read from the admin's color tokens at runtime (never hardcoded).

/**
 * Resolves a `Colors` token (`var(--name)`) to its current value on `element`. amCharts draws on canvas, so it cannot
 * use CSS custom properties directly. The admin defines the tokens on its theme wrapper, so pass an element inside it.
 */
export function resolveToken(
  token: Colors,
  element: Element,
): string | undefined {
  const name = /var\((--[^)]+)\)/.exec(token)?.[1];
  if (!name) {
    return undefined;
  }
  const value = getComputedStyle(element).getPropertyValue(name).trim();
  return value.startsWith("#") || value.startsWith("rgb") ? value : undefined;
}

export interface ChartTokens {
  readonly text: am5.Color;
  readonly textLow: am5.Color;
  readonly grid: am5.Color;
  readonly tooltip: am5.Color;
  readonly tooltipText: am5.Color;
}

export function getChartTokens(element: Element): ChartTokens {
  // Fallbacks match the design system tokens.css values in case a token is missing at runtime.
  const read = (token: Colors, fallback: string) =>
    am5.color(resolveToken(token, element) ?? fallback);

  return {
    text: read(Colors.TextDefaultOnLight, "#151515"),
    textLow: read(Colors.TextLowEmphasis, "#525252"),
    grid: read(Colors.DividerDefault, "#dfdfdf"),
    tooltip: read(Colors.TooltipBackground, "#151515"),
    tooltipText: read(Colors.TextDefaultOnDark, "#ffffff"),
  };
}

/**
 * Height (px) kept free at the bottom of every chart for the amCharts logo (drawn without a license).
 */
export const chartLogoSpace = 28;

/**
 * Creates the amCharts root with the admin font and room for the amCharts logo.
 */
export function createChartRoot(elementId: string): am5.Root {
  const root = am5.Root.new(elementId);
  const font = am5.Theme.new(root);
  font.rule("Label").setAll({ fontFamily: "GT Walsheim, sans-serif" });
  root.setThemes([am5ThemesAnimated.new(root), font]);
  root.container.set("paddingBottom", chartLogoSpace);
  return root;
}
