import type { ConfigurationPackage, MetadataImportResult } from "@/api/queries";
import { t } from "@/i18n/i18n";

export const maxPackageBytes = 5 * 1024 * 1024;

type Outcome = MetadataImportResult["items"][number]["outcome"];

export const outcomeLabels: Record<Outcome, string> = {
  Created: t("Will be added"),
  Updated: t("Will be changed"),
  Unchanged: t("Already the same"),
  Conflict: t("Differs here; not overwritten"),
  Invalid: t("Invalid"),
};

export const kindLabels: Record<string, string> = {
  valueList: t("Value list"),
  type: t("Type"),
  field: t("Field"),
  rule: t("Rule"),
  lifecycle: t("Lifecycle"),
  slaCalendar: t("SLA calendar"),
  slaPolicy: t("SLA policy"),
  approvalPolicy: t("Approval policy"),
  catalogItem: t("Catalog item"),
  command: t("Command"),
  cmdbCommand: t("Configuration item command"),
  automationRule: t("Automation rule"),
  package: t("Package"),
};

export const sectionLabels = {
  valueLists: t("value lists"),
  types: t("types"),
  slaCalendars: t("SLA calendars"),
  slaPolicies: t("SLA policies"),
  approvalPolicies: t("approval policies"),
  catalogItems: t("catalog items"),
  commands: t("commands"),
  cmdbCommands: t("configuration item commands"),
  automationRules: t("automation rules"),
} satisfies Partial<Record<keyof ConfigurationPackage, string>>;

/** What ticking a whole section is called. */
export const wholeSectionLabels: Readonly<Record<keyof typeof sectionLabels, string>> = {
  valueLists: t("All value lists"),
  types: t("All types"),
  slaCalendars: t("All SLA calendars"),
  slaPolicies: t("All SLA policies"),
  approvalPolicies: t("All approval policies"),
  catalogItems: t("All catalog items"),
  commands: t("All commands"),
  cmdbCommands: t("All configuration item commands"),
  automationRules: t("All automation rules"),
};

export type Section = keyof typeof sectionLabels;

/** The sections an export left out, because the person exporting can't manage them. */
export function missingSections(pkg: ConfigurationPackage): string[] {
  return (Object.keys(sectionLabels) as Section[]).filter((section) => !pkg[section]).map((section) => sectionLabels[section]);
}

/** Reads a package file's text. Only the shape needed to send it is checked; the server checks the rest. */
export function parsePackage(text: string): { pkg: ConfigurationPackage } | { error: string } {
  let value: unknown;
  try {
    value = JSON.parse(text);
  } catch {
    return { error: t("The file isn't valid JSON.") };
  }
  if (typeof value !== "object" || value === null || Array.isArray(value) || typeof (value as { formatVersion?: unknown }).formatVersion !== "number") {
    return { error: t("The file isn't a configuration package: it has no formatVersion.") };
  }
  return { pkg: value as ConfigurationPackage };
}

export function countOutcomes(result: MetadataImportResult): Record<Outcome, number> {
  const counts: Record<Outcome, number> = { Created: 0, Updated: 0, Unchanged: 0, Conflict: 0, Invalid: 0 };
  for (const item of result.items) counts[item.outcome] += 1;
  return counts;
}

/** A checked package can be applied when nothing conflicts or is invalid and something would change. */
export function canApply(result: MetadataImportResult): boolean {
  const counts = countOutcomes(result);
  return counts.Conflict === 0 && counts.Invalid === 0 && counts.Created + counts.Updated > 0;
}

export function packageFileName(now: Date): string {
  const pad = (n: number) => String(n).padStart(2, "0");
  return `noetrum-configuration-${now.getFullYear()}-${pad(now.getMonth() + 1)}-${pad(now.getDate())}.json`;
}
