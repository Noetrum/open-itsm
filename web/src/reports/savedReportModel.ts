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
  else if (next.form === "Number" || (next.form === "Lines" && !next.interval)) next.form = "Bars";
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

/** Colors in a fixed order; what's left over is gray. */
const seriesColors = ["bg-series-1", "bg-series-2", "bg-series-3", "bg-series-4", "bg-series-5"] as const;
const seriesStrokes = ["stroke-series-1", "stroke-series-2", "stroke-series-3", "stroke-series-4", "stroke-series-5"] as const;
const isLeftOver = (series: ReportFigures["series"][number]) => series.isOther;

export const colorOf = (series: ReportFigures["series"][number], index: number) => (isLeftOver(series) ? "bg-muted-foreground/60" : (seriesColors[index] ?? "bg-muted-foreground/60"));
export const strokeOf = (series: ReportFigures["series"][number], index: number) =>
  isLeftOver(series) ? "stroke-muted-foreground/60" : (seriesStrokes[index] ?? "stroke-muted-foreground/60");
