import type { ConfigurationItem, RelationshipKind } from "@/api/queries";
import { isEmpty } from "@/forms/formRules";

type Me = { permissions: readonly { permission: string }[] } | undefined;

const has = (me: Me, permission: string) => me?.permissions.some((p) => p.permission === permission) ?? false;

/** Only hides controls; the API enforces access. */
export const canReadCmdb = (me: Me) => has(me, "cmdb.read");

export const canManageCmdb = (me: Me) => has(me, "cmdb.manage");

/** Setting fields on many items at once. */
export const canBulkUpdateCmdb = (me: Me) => canManageCmdb(me) && has(me, "cmdb.bulk_update");

export const canReadCmdbHistory = (me: Me) => has(me, "cmdb.read_history");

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

/** The server's limit on sources in an order of precedence. */
export const precedenceLimit = 10;

/** A source in an order of precedence or on a field, as people read it: "People" or an integration's client id. */
export function sourceLabel(source: string): string {
  return source === "people" ? "People" : source.replace(/^client:/, "");
}

export const identificationLimits = { rules: 5, fieldsPerRule: 3 } as const;

/** Mirrors the server's checks of identification rules, so mistakes show before saving. Null when they're fine. */
export function checkIdentificationRules(rules: readonly (readonly string[])[]): string | null {
  if (rules.length > identificationLimits.rules) return `A type can have at most ${identificationLimits.rules} rules.`;
  const seen = new Set<string>();
  for (const [i, rule] of rules.entries()) {
    if (rule.length === 0 || rule.length > identificationLimits.fieldsPerRule) return `Rule ${i + 1} needs 1-${identificationLimits.fieldsPerRule} fields.`;
    if (new Set(rule).size !== rule.length) return `Rule ${i + 1} names a field twice.`;
    const fields = [...rule].sort().join(",");
    if (seen.has(fields)) return `Rule ${i + 1} repeats another rule's fields.`;
    seen.add(fields);
  }
  return null;
}

/** An item as its type's rules see it, as on the server: core fields at the root, extension fields under ext. */
export const ciRecord = (item: ConfigurationItem) => ({
  typeKey: item.typeKey,
  name: item.name,
  description: item.description,
  status: item.status,
  ownerGroupId: item.ownerGroup?.id ?? null,
  ext: item.ext ?? {},
});
