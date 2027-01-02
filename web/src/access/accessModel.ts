import type { PermissionInfo } from "@/api/integrations";
import type { Grant } from "@/api/access";
import { t } from "@/i18n/i18n";

export const scopes = ["Own", "Assigned", "Group", "All"] as const;

export const scopeNames: Readonly<Record<(typeof scopes)[number], string>> = { Own: t("Own|scope"), Assigned: t("Assigned|scope"), Group: t("Group|scope"), All: t("All|scope") };
const scopeName = (scope: string) => (scopes as readonly string[]).includes(scope) ? scopeNames[scope as (typeof scopes)[number]] : scope;

/** Grants by permission: a scoped permission can be granted at several scopes; an unscoped one has none. */
export type GrantSet = ReadonlyMap<string, ReadonlySet<string>>;

export function toGrantSet(grants: readonly Grant[]): GrantSet {
  const set = new Map<string, Set<string>>();
  for (const g of grants) {
    const entry = set.get(g.permission) ?? new Set<string>();
    if (g.scope) entry.add(g.scope);
    set.set(g.permission, entry);
  }
  return set;
}

/** Grants to send, in a stable order. A scoped permission with no scope chosen is left out. */
export function toGrants(set: GrantSet, catalog: readonly PermissionInfo[]): Grant[] {
  const scoped = new Set(catalog.filter((p) => p.isScoped).map((p) => p.name));
  return [...set.entries()]
    .sort(([a], [b]) => a.localeCompare(b))
    .flatMap(([permission, chosen]): Grant[] =>
      scoped.has(permission) ? scopes.filter((s) => chosen.has(s)).map((scope) => ({ permission, scope })) : [{ permission, scope: null }],
    );
}

export function toggle(set: GrantSet, permission: string, scope: string | null, on: boolean): GrantSet {
  const next = new Map([...set.entries()].map(([k, v]) => [k, new Set(v)]));
  if (scope === null) {
    if (on) next.set(permission, new Set());
    else next.delete(permission);
    return next;
  }
  const entry = next.get(permission) ?? new Set<string>();
  if (on) entry.add(scope);
  else entry.delete(scope);
  if (entry.size === 0) next.delete(permission);
  else next.set(permission, entry);
  return next;
}

/** A readable summary of grants, e.g. "workitems.read (Group, Own), audit.read". */
export function describeGrants(grants: readonly Grant[]): string {
  const set = toGrantSet(grants);
  return [...set.entries()].map(([p, s]) => (s.size === 0 ? p : `${p} (${[...s].map(scopeName).join(", ")})`)).join(", ");
}

const keyPattern = /^[a-z][a-z0-9_]{1,62}$/;

export function roleKeyError(key: string): string | undefined {
  return keyPattern.test(key) ? undefined : t("Use 2 to 63 lowercase letters, digits and underscores, starting with a letter.");
}

/** A datetime-local value as an instant, or undefined when empty or invalid. */
export function expiryFrom(value: string): string | undefined {
  if (!value) return undefined;
  const at = new Date(value);
  return Number.isNaN(at.getTime()) ? undefined : at.toISOString();
}
