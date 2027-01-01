import type { ReportDefinition, ReportFigures, ReportSharing } from "@/api/queries";
import { formatDay } from "@/lib/dates";
import { formatDuration } from "@/time/duration";
import { formatHours, niceMax } from "./reportModel";
import { locale } from "@/i18n/i18n";

export type Measure = ReportDefinition["measure"];
export type Interval = NonNullable<ReportDefinition["interval"]>;
export type Category = ReportFigures["categories"][number];

export const measures: readonly { key: Measure; label: string }[] = [
  { key: "Tickets", label: "Number of tickets" },
  { key: "HoursToResolve", label: "Mean time to resolve" },
  { key: "TimeSpent", label: "Time spent" },
  { key: "Rating", label: "Mean rating" },
];

const fieldLabels: Record<string, string> = {
  assignmentGroupId: "Team",
  assigneeId: "Assignee",
  priority: "Priority",
  stateCategory: "State",
  status: "Status",
  typeKey: "Type",
};

/** What each measure can be broken down by, as the server allows it: only counts can be by person. */
const fieldsOf: Record<Measure, readonly string[]> = {
  Tickets: ["assignmentGroupId", "assigneeId", "priority", "stateCategory", "status", "typeKey"],
  HoursToResolve: ["assignmentGroupId", "priority", "typeKey"],
  TimeSpent: ["assignmentGroupId", "typeKey"],
  Rating: ["assignmentGroupId", "priority", "typeKey"],
};

export const fieldsFor = (measure: Measure) => fieldsOf[measure].map((key) => ({ key, label: fieldLabels[key] ?? key }));

export const intervals: readonly Interval[] = ["Day", "Week", "Month"];

export const periods: readonly { days: number; label: string }[] = [
  { days: 7, label: "Last 7 days" },
  { days: 30, label: "Last 30 days" },
  { days: 90, label: "Last 90 days" },
  { days: 180, label: "Last 6 months" },
  { days: 365, label: "Last 12 months" },
  { days: 730, label: "Last 2 years" },
];

const daysIn: Record<Interval, number> = { Day: 1, Week: 7, Month: 30 };
const maxIntervals = 62;

/** Whether this many days at this interval can be shown, as the server limits it. */
export const fits = (days: number, interval: Interval) => Math.floor(days / daysIn[interval]) <= maxIntervals;

/** The forms a report that's broken down can have. Only what adds up can be a pie. */
export function formsFor(report: ReportDefinition): readonly { key: ReportDefinition["form"]; label: string }[] {
  if (report.interval) {
    return [
      { key: "Bars", label: "Bars" },
      { key: "Lines", label: "Lines" },
      { key: "Table", label: "Table" },
    ];
  }
  const canBePie = !report.splitBy && (report.measure === "Tickets" || report.measure === "TimeSpent");
  return [
    { key: "Bars", label: "Horizontal bars" },
    { key: "Columns", label: "Vertical bars" },
    ...(canBePie ? [{ key: "Pie", label: "Pie" } as const] : []),
    { key: "Table", label: "Table" },
  ];
}

/** The closest definition that makes sense, after a change: a field the measure can't use goes, and the form follows. */
export function settle(report: ReportDefinition): ReportDefinition {
  const fields = fieldsOf[report.measure];
  const next = { ...report };
  if (next.groupBy && !fields.includes(next.groupBy)) next.groupBy = null;
  if (next.interval) {
    next.groupBy = null;
    next.days ??= 30;
    const { days } = next;
    if (!fits(days, next.interval)) next.interval = intervals.find((i) => fits(days, i)) ?? "Month";
  }
  const broken = next.groupBy !== null || next.interval !== null;
  if (next.measure !== "Tickets" || !broken || next.splitBy === next.groupBy) next.splitBy = null;
  if (!broken) next.form = "Number";
  else if (!formsFor(next).some((f) => f.key === next.form)) next.form = "Bars";
  return next;
}

export const newReport: ReportDefinition = { measure: "Tickets", filter: "true", days: 30, on: "Created", groupBy: "assignmentGroupId", interval: null, splitBy: null, form: "Bars" };

/** A figure as people read it, such as "12", "3.1 days", "1 h 30 min" or "4.3". */
export function formatFigure(measure: Measure, value: number | null | undefined): string {
  if (value === null || value === undefined) return "—";
  if (measure === "HoursToResolve") return formatHours(value);
  if (measure === "TimeSpent") return formatDuration(Math.round(value));
  if (measure === "Rating") return value.toFixed(1);
  return value.toLocaleString(locale());
}

/** Where the axis ends: a round number in the unit people read. */
export function axisMax(measure: Measure, highest: number): number {
  if (measure === "Rating") return 5;
  if (measure === "TimeSpent") return niceMax(Math.max(1, highest / 60)) * 60;
  if (measure === "HoursToResolve" && highest >= 48) return niceMax(highest / 24) * 24;
  return niceMax(Math.max(1, highest));
}

const monthFormat = new Intl.DateTimeFormat(locale(), { month: "short", year: "numeric", timeZone: "UTC" });
const dayFormat = new Intl.DateTimeFormat(locale(), { month: "short", day: "numeric", timeZone: "UTC" });

/** A period's name, in full or short enough for an axis. Fields already have theirs. */
export function categoryLabel(category: Category, interval: ReportDefinition["interval"], short = false): string {
  if (!interval || category.key === null) return category.label;
  if (interval === "Month") return monthFormat.format(new Date(`${category.key}T00:00:00Z`));
  if (short) return dayFormat.format(new Date(`${category.key}T00:00:00Z`));
  return interval === "Week" ? `Week of ${formatDay(category.key)}` : formatDay(category.key);
}

/** "Number of tickets by team, last 30 days". */
export function describeReport(report: ReportDefinition): string {
  const what = measures.find((m) => m.key === report.measure)?.label ?? report.measure;
  const field = (key: string) => (fieldLabels[key] ?? key).toLowerCase();
  const by = [report.interval?.toLowerCase(), report.groupBy && field(report.groupBy), report.splitBy && field(report.splitBy)].filter(Boolean).join(" and ");
  const when = report.days === null ? "any time" : (periods.find((p) => p.days === report.days)?.label.toLowerCase() ?? `last ${report.days} days`);
  return `${what}${by && ` by ${by}`}, ${when}`;
}

export function describeSharing({ audience, roles }: ReportSharing, roleNames: ReadonlyMap<string, string>): string {
  if (audience === "Private") return "Only you";
  if (audience === "Everyone") return "Everyone with reports";
  return roles.map((r) => roleNames.get(r) ?? r).join(", ");
}

/** A color for a bar and for a line. Whole class names, so the stylesheet has them. */
export interface ChartColor {
  bg: string;
  stroke: string;
}

const seriesColors: readonly ChartColor[] = [
  { bg: "bg-series-1", stroke: "stroke-series-1" },
  { bg: "bg-series-2", stroke: "stroke-series-2" },
  { bg: "bg-series-3", stroke: "stroke-series-3" },
  { bg: "bg-series-4", stroke: "stroke-series-4" },
  { bg: "bg-series-5", stroke: "stroke-series-5" },
  { bg: "bg-series-6", stroke: "stroke-series-6" },
  { bg: "bg-series-7", stroke: "stroke-series-7" },
  { bg: "bg-series-8", stroke: "stroke-series-8" },
];
const rankColors: readonly ChartColor[] = [
  { bg: "bg-rank-1", stroke: "stroke-rank-1" },
  { bg: "bg-rank-2", stroke: "stroke-rank-2" },
  { bg: "bg-rank-3", stroke: "stroke-rank-3" },
  { bg: "bg-rank-4", stroke: "stroke-rank-4" },
  { bg: "bg-rank-5", stroke: "stroke-rank-5" },
];
const otherColor: ChartColor = { bg: "bg-muted-foreground/60", stroke: "stroke-muted-foreground/60" };
const noValueColor: ChartColor = { bg: "bg-muted-foreground", stroke: "stroke-muted-foreground" };
const states = ["New", "Active", "Pending", "Resolved", "Closed"];

/** Colors in a fixed order; what's left over is gray. */
export const colorOf = (series: ReportFigures["series"][number], index: number): ChartColor => (series.isOther ? otherColor : (seriesColors[index] ?? otherColor));

/** What all series of a category add up to. */
export const totalAt = (figures: ReportFigures, index: number) => figures.series.reduce((sum, s) => sum + (s.values[index] ?? 0), 0);

/**
 * A color for each category. Priorities and states always have the same one. Otherwise the largest values get one each,
 * in reading order, and the rest are gray: there are no more colors that people can tell apart.
 */
export function categoryColors(figures: ReportFigures, groupBy: ReportDefinition["groupBy"]): ChartColor[] {
  const largest = figures.categories
    .map((c, i) => ({ c, i, value: totalAt(figures, i) }))
    .filter(({ c }) => !c.isOther && c.key !== null)
    .sort((a, b) => b.value - a.value)
    .slice(0, seriesColors.length)
    .map(({ i }) => i)
    .sort((a, b) => a - b);
  return figures.categories.map((c, i) => {
    if (c.isOther) return otherColor;
    if (c.key === null) return noValueColor;
    if (groupBy === "priority") return rankColors[Number(c.key) - 1] ?? otherColor;
    return seriesColors[groupBy === "stateCategory" ? states.indexOf(c.key) : largest.indexOf(i)] ?? otherColor;
  });
}

export interface BarPart {
  key: string;
  color: string;
  size: string;
}

/** The parts of a stacked bar, each giving up the gap that follows it, so the whole stays as long as its total. */
export function partsOf(figures: ReportFigures, index: number, max: number, color?: ChartColor): BarPart[] {
  const parts = figures.series.map((series, n) => ({ series, color: color ?? colorOf(series, n), value: series.values[index] ?? 0 })).filter((p) => p.value > 0);
  return parts.map((p, n) => ({ key: p.series.key ?? p.series.label, color: p.color.bg, size: `max(1px, calc(${(p.value / max) * 100}% - ${n < parts.length - 1 ? 2 : 0}px))` }));
}

export interface PieSlice {
  category: Category;
  color: ChartColor;
  value: number;
  /** Of the whole, from 0 to 1. */
  share: number;
  /** Where it starts, from 0 to 1. */
  start: number;
}

/** The parts of a whole. Those without a color of their own are one slice, "Other". */
export function slicesOf(figures: ReportFigures, groupBy: ReportDefinition["groupBy"]): PieSlice[] {
  const colors = categoryColors(figures, groupBy);
  const all = figures.categories.map((category, i) => ({ category, color: colors[i] ?? otherColor, value: totalAt(figures, i) })).filter((s) => s.value > 0);
  const rest = all.filter((s) => s.color === otherColor);
  const shown = all.filter((s) => s.color !== otherColor);
  if (rest.length === 1) shown.push(...rest);
  else if (rest.length > 1) shown.push({ category: { key: null, label: "Other", isOther: true, filter: null }, color: otherColor, value: rest.reduce((sum, s) => sum + s.value, 0) });
  const whole = shown.reduce((sum, s) => sum + s.value, 0);
  let start = 0;
  return shown.map((s) => {
    const slice = { ...s, share: s.value / whole, start };
    start += slice.share;
    return slice;
  });
}
