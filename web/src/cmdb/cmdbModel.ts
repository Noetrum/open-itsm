import type { RelationshipKind } from "@/api/queries";
import { isEmpty, type Field } from "@/forms/formRules";

type Me = { permissions: readonly { permission: string }[] } | undefined;

const has = (me: Me, permission: string) => me?.permissions.some((p) => p.permission === permission) ?? false;

/** Only hides controls; the API enforces access. */
export const canReadCmdb = (me: Me) => has(me, "cmdb.read");

export const canManageCmdb = (me: Me) => has(me, "cmdb.manage");

export const relationshipKinds: readonly RelationshipKind[] = ["DependsOn", "RunsOn", "HostedOn", "ConnectedTo", "Contains", "Uses"];

const outgoing: Record<string, string> = {
  DependsOn: "depends on",
  RunsOn: "runs on",
  HostedOn: "is hosted on",
  ConnectedTo: "is connected to",
  Contains: "contains",
  Uses: "uses",
};

const incoming: Record<string, string> = {
  DependsOn: "is needed by",
  RunsOn: "runs",
  HostedOn: "hosts",
  ConnectedTo: "is connected to",
  Contains: "is part of",
  Uses: "is used by",
};

/** How the item relates to the other end, read from the item's side. Unknown kinds are shown as they are. */
export function relationshipPhrase(kind: string, direction: string): string {
  const phrases = direction === "Incoming" ? incoming : outgoing;
  return phrases[kind] ?? (direction === "Incoming" ? `(${kind}, incoming)` : kind);
}

/** Server limits (ConfigurationItem.*MaxLength). */
export const ciLimits = { name: 200, description: 4000 } as const;

/**
 * The extension values to store when saving a configuration item, which replaces them all: empty values are left
 * out, and fields the form hides keep their saved values rather than losing them.
 */
export function extensionValues(ext: Readonly<Record<string, unknown>>, hidden: ReadonlySet<string>, saved: Readonly<Record<string, unknown>> | null): Record<string, unknown> {
  const result: Record<string, unknown> = {};
  for (const [key, value] of Object.entries(ext)) {
    if (!hidden.has(key) && !isEmpty(value)) result[key] = value;
  }
  for (const key of hidden) {
    const value = saved?.[key];
    if (!isEmpty(value)) result[key] = value;
  }
  return result;
}

const dateTime = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "short" });

function text(field: Field | undefined, value: unknown): string {
  const label = (key: unknown) => (typeof key === "string" ? (field?.choices.find((c) => c.key === key)?.label ?? key) : JSON.stringify(key));
  if (typeof value === "boolean") return value ? "Yes" : "No";
  if (Array.isArray(value)) return value.map(label).join(", ");
  if (field?.type === "Choice") return label(value);
  if (field?.type === "DateTime" && typeof value === "string" && !Number.isNaN(Date.parse(value))) return dateTime.format(new Date(value));
  return typeof value === "string" ? value : JSON.stringify(value);
}

/** Extension values to show, labelled by the type's fields in their order; values of unknown fields come last, by key. */
export function extensionDisplay(fields: readonly Field[], ext: Readonly<Record<string, unknown>> | null): { key: string; label: string; text: string }[] {
  const values = ext ?? {};
  const known = fields.filter((f) => !isEmpty(values[f.key])).map((f) => ({ key: f.key, label: f.label, text: text(f, values[f.key]) }));
  const unknown = Object.keys(values)
    .filter((key) => !fields.some((f) => f.key === key) && !isEmpty(values[key]))
    .sort()
    .map((key) => ({ key, label: key, text: text(undefined, values[key]) }));
  return [...known, ...unknown];
}
