import type { ReportExportLevel, ReportFile, ReportImportItem, ReportImportResult } from "@/api/queries";
import { plural, t } from "@/i18n/i18n";

/** As much as the server takes. */
export const maxReportFileBytes = 1024 * 1024;

export const exportLevels: readonly { key: ReportExportLevel; label: string }[] = [
  { key: "Everyone", label: t("Shared with everyone who can see reports") },
  { key: "Roles", label: t("Also those shared with some roles") },
  { key: "All", label: t("Everything I can see, including my private ones") },
];

export const outcomeLabels: Record<ReportImportItem["outcome"], string> = {
  Created: t("Will be added"),
  Updated: t("Will be changed"),
  Unchanged: t("You already have it"),
  Conflict: t("Can't be added"),
  Invalid: t("Can't be added"),
};

export interface FileEntry {
  /** Unique in the file: reports and dashboards can have the same key. */
  id: string;
  kind: "report" | "dashboard";
  name: string;
}

export const entryId = (kind: string, key: string) => `${kind}:${key}`;

export const entriesOf = (file: ReportFile): FileEntry[] => [
  ...(file.reports ?? []).map((r) => ({ id: entryId("report", r.key), kind: "report" as const, name: r.name })),
  ...(file.dashboards ?? []).map((d) => ({ id: entryId("dashboard", d.key), kind: "dashboard" as const, name: d.name })),
];

const isRecord = (value: unknown): value is Record<string, unknown> => typeof value === "object" && value !== null && !Array.isArray(value);
const isList = (value: unknown, check: (item: Record<string, unknown>) => boolean) =>
  value === undefined || value === null || (Array.isArray(value) && value.every((item) => isRecord(item) && check(item)));
const isNamed = (item: Record<string, unknown>) => typeof item.key === "string" && typeof item.name === "string";

/** Reads a file's text. Only what this page uses is checked; the server checks the rest. */
export function parseReportFile(text: string): { file: ReportFile } | { error: string } {
  let value: unknown;
  try {
    value = JSON.parse(text);
  } catch {
    return { error: t("The file isn't valid JSON.") };
  }
  const isReportFile =
    isRecord(value) &&
    typeof value.formatVersion === "number" &&
    ("reports" in value || "dashboards" in value) &&
    isList(value.reports, isNamed) &&
    isList(value.dashboards, (d) => isNamed(d) && isList(d.tiles, (tile) => typeof tile.report === "string"));
  return isReportFile ? { file: value as unknown as ReportFile } : { error: t("The file isn't an export of reports and dashboards.") };
}

/** The file with only the chosen entries. Dashboards lose the reports that aren't chosen, and say how many. */
export function selectFrom(file: ReportFile, chosen: ReadonlySet<string>): ReportFile {
  return {
    ...file,
    reports: (file.reports ?? []).filter((r) => chosen.has(entryId("report", r.key))),
    dashboards: (file.dashboards ?? [])
      .filter((d) => chosen.has(entryId("dashboard", d.key)))
      .map((d) => {
        const tiles = (d.tiles ?? []).filter((tile) => chosen.has(entryId("report", tile.report)));
        return { ...d, tiles, missingReports: (d.missingReports ?? 0) + (d.tiles?.length ?? 0) - tiles.length };
      }),
  };
}

export const isRefused = (item: ReportImportItem) => item.outcome === "Conflict" || item.outcome === "Invalid";

/** Nothing was refused, and something would be added. */
export const canImport = (result: ReportImportResult) => !result.items.some(isRefused) && result.items.some((item) => item.outcome === "Created");

/** "3 reports and 1 dashboard", without what there's none of. */
export function describeCounts(items: readonly { kind: string }[]): string {
  const reportCount = items.filter((item) => item.kind === "report").length;
  const dashboardCount = items.length - reportCount;
  const reports = plural(reportCount, "{count} report", "{count} reports");
  const dashboards = plural(dashboardCount, "{count} dashboard", "{count} dashboards");
  if (items.length === 0) return t("nothing");
  if (dashboardCount === 0) return reports;
  return reportCount === 0 ? dashboards : t("{reports} and {dashboards}", { reports, dashboards });
}
