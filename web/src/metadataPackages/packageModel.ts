import type { ConfigurationPackage, MetadataImportResult } from "@/api/queries";

export const maxPackageBytes = 5 * 1024 * 1024;

type Outcome = MetadataImportResult["items"][number]["outcome"];

export const outcomeLabels: Record<Outcome, string> = {
  Created: "Will be added",
  Updated: "Will be changed",
  Unchanged: "Already the same",
  Conflict: "Differs here; not overwritten",
  Invalid: "Invalid",
};

export const kindLabels: Record<string, string> = {
  valueList: "Value list",
  type: "Type",
  field: "Field",
  rule: "Rule",
  lifecycle: "Lifecycle",
  slaCalendar: "SLA calendar",
  slaPolicy: "SLA policy",
  approvalPolicy: "Approval policy",
  catalogItem: "Catalog item",
  command: "Command",
  cmdbCommand: "Configuration item command",
  automationRule: "Automation rule",
  package: "Package",
};

export const sectionLabels = {
  valueLists: "value lists",
  types: "types",
  slaCalendars: "SLA calendars",
  slaPolicies: "SLA policies",
  approvalPolicies: "approval policies",
  catalogItems: "catalog items",
  commands: "commands",
  cmdbCommands: "configuration item commands",
  automationRules: "automation rules",
} satisfies Partial<Record<keyof ConfigurationPackage, string>>;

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
    return { error: "The file isn't valid JSON." };
  }
  if (typeof value !== "object" || value === null || Array.isArray(value) || typeof (value as { formatVersion?: unknown }).formatVersion !== "number") {
    return { error: "The file isn't a configuration package: it has no formatVersion." };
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
