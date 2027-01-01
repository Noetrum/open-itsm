import type { ResolvedType, Schemas, WorkItem } from "@/api/client";
import { midSentence, shipped, t } from "@/i18n/i18n";

export type CoreField = Schemas["CoreFieldDto"];
export type ItilValue = string | number | boolean | null;
export type ItilValues = Record<string, ItilValue>;

/** Paths the requester sees in the portal; the rest is for the service desk. */
export const portalPaths: readonly string[] = ["category", "subcategory", "businessJustification"];

/** Paths that only matter when resolving, so the create form leaves them out. */
export const resolutionPaths: readonly string[] = ["resolutionCode", "resolutionNotes"];

/** A work item's ITIL values keyed by the paths the API reads and writes. */
export function itilValuesOf(item: WorkItem): ItilValues {
  const { requestedFor, ...rest } = item.itil;
  return { ...rest, requestedForId: requestedFor?.id ?? null };
}

/**
 * Active choices for a list field, narrowed to the selected parent when the field has one (no parent
 * selected means nothing to offer), plus the value already held even if it's inactive, so it stays visible.
 */
export function coreChoices(field: CoreField, values: Readonly<ItilValues>): { key: string; label: string }[] {
  const parent = field.parentPath ? values[field.parentPath] : undefined;
  const offered = field.choices.filter((c) => c.isActive && (!field.parentPath || c.parentKey === parent));
  const held = values[field.path];
  if (typeof held === "string" && held !== "" && !offered.some((c) => c.key === held)) {
    const known = field.choices.find((c) => c.key === held);
    return [...offered, { key: held, label: known?.label ?? held }].map(({ key, label }) => ({ key, label: shipped(label) }));
  }
  return offered.map(({ key, label }) => ({ key, label: shipped(label) }));
}

/**
 * Sets one value and clears dependants (e.g. subcategory) whose value doesn't belong to the new parent,
 * so the form never submits a child the server would reject.
 */
export function withValue(fields: readonly CoreField[], values: Readonly<ItilValues>, path: string, value: ItilValue): ItilValues {
  const next: ItilValues = { ...values, [path]: value === "" ? null : value };
  for (const child of fields.filter((f) => f.parentPath === path)) {
    const current = next[child.path];
    if (current === null || current === undefined) continue;
    const choice = child.choices.find((c) => c.key === current);
    if (choice?.parentKey !== next[path]) Object.assign(next, withValue(fields, next, child.path, null));
  }
  return next;
}

/** A value as people read it: list labels, level labels, Yes/No, or a formatted date. Null when unset. */
export function displayItil(field: CoreField, value: unknown, format: (iso: string) => string = (iso) => iso): string | null {
  if (isUnset(value)) return null;
  switch (field.kind) {
    case "Choice":
      return shipped(field.choices.find((c) => c.key === value)?.label ?? String(value));
    case "Level": {
      const level = field.levels.find((l) => l.value === value);
      return level ? `${level.value} – ${shipped(level.label)}` : String(value);
    }
    case "Boolean":
      return value === true ? t("Yes") : t("No");
    case "DateTime":
      return typeof value === "string" ? format(value) : String(value);
    default:
      return String(value);
  }
}

/** Only the paths whose value changed, with `null` clearing a value, for a JSON Merge Patch. */
export function itilPatch(fields: readonly CoreField[], before: Readonly<ItilValues>, after: Readonly<ItilValues>): ItilValues {
  const patch: ItilValues = {};
  for (const { path } of fields) {
    const was = isUnset(before[path]) ? null : before[path];
    const now = isUnset(after[path]) ? null : after[path];
    if (was !== now) patch[path] = now;
  }
  return patch;
}

/** Required-to-resolve fields still empty; the server enforces the same rule on Resolved and Closed. */
export function missingToResolve(fields: readonly CoreField[], values: Readonly<ItilValues>): CoreField[] {
  return fields.filter((f) => f.requiredToResolve && isUnset(values[f.path]));
}

function isUnset(value: unknown): boolean {
  return value === undefined || value === null || (typeof value === "string" && value.trim() === "");
}

/**
 * The built-in fields a create form offers: the portal asks only what a requester can answer, the
 * console leaves resolution to later, and requested-for needs people.read to look people up.
 */
export function createFormFields(fields: readonly CoreField[], { portal, canReadPeople }: { portal: boolean; canReadPeople: boolean }): CoreField[] {
  return fields.filter((f) =>
    portal ? portalPaths.includes(f.path) : !resolutionPaths.includes(f.path) && (f.kind !== "Person" || canReadPeople),
  );
}

/** Status choices: the current status plus the moves the lifecycle allows from it. */
export function statusOptions(type: Pick<ResolvedType, "lifecycle">, current: string, currentLabel: string): { key: string; label: string; stateCategory: string | null }[] {
  const lifecycle = type.lifecycle;
  const find = (key: string) => lifecycle?.statuses.find((s) => s.key === key);
  const keys = [current, ...(lifecycle?.transitions[current] ?? []).filter((k) => k !== current)];
  return keys.map((key) => {
    const status = find(key);
    return { key, label: key === current ? currentLabel : (status?.label ?? key), stateCategory: status?.stateCategory ?? null };
  });
}

/** Marks a portal submission as such. Types without a channel field (only incidents and requests have one) would reject it. */
export function withPortalChannel(fields: readonly CoreField[], values: Readonly<ItilValues>): ItilValues {
  return fields.some((f) => f.path === "channel") ? { ...values, channel: "portal" } : { ...values };
}

/** Date-times earlier than the field they can't precede (planned end before planned start), keyed by path. */
export function orderErrors(fields: readonly CoreField[], values: Readonly<ItilValues>): Record<string, string> {
  const errors: Record<string, string> = {};
  for (const field of fields) {
    const earliest = field.notBeforePath ? fields.find((f) => f.path === field.notBeforePath) : undefined;
    const at = values[field.path];
    const from = earliest ? values[earliest.path] : undefined;
    if (earliest && typeof at === "string" && typeof from === "string" && Date.parse(at) < Date.parse(from)) {
      errors[field.path] = t("{field} can't be before {other}.", { field: shipped(field.label), other: midSentence(shipped(earliest.label)) });
    }
  }
  return errors;
}
