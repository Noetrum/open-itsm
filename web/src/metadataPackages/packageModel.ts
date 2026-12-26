import type { MetadataImportResult, MetadataPackage } from "@/api/queries";

export const maxPackageBytes = 5 * 1024 * 1024;

type Outcome = MetadataImportResult["items"][number]["outcome"];

export const outcomeLabels: Record<Outcome, string> = {
  Created: "Will be added",
  Updated: "New or changed values",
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
  package: "Package",
};

/** Reads a package file's text. Only the shape needed to send it is checked; the server checks the rest. */
export function parsePackage(text: string): { pkg: MetadataPackage } | { error: string } {
  let value: unknown;
  try {
    value = JSON.parse(text);
  } catch {
    return { error: "The file isn't valid JSON." };
  }
  if (typeof value !== "object" || value === null || Array.isArray(value) || typeof (value as { formatVersion?: unknown }).formatVersion !== "number") {
    return { error: "The file isn't a metadata package: it has no formatVersion." };
  }
  return { pkg: value as MetadataPackage };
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
  return `noetrum-metadata-${now.getFullYear()}-${pad(now.getMonth() + 1)}-${pad(now.getDate())}.json`;
}
