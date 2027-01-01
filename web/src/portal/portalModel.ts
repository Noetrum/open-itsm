import type { Schemas } from "@/api/client";
import { t } from "@/i18n/i18n";

export type TypeSummary = Schemas["TypeSummaryDto"];
type Me = Schemas["MeResponse"];

export interface CatalogSection {
  title: string;
  description: string;
  types: TypeSummary[];
}

const sections: readonly { root: string; title: string; description: string }[] = [
  { root: "incident", title: t("Report an issue"), description: t("Something is broken or not working as it should.") },
  { root: "service_request", title: t("Request something"), description: t("Ask for access, equipment or a service.") },
];

function descendsFrom(byKey: ReadonlyMap<string, TypeSummary>, type: TypeSummary, root: string): boolean {
  for (let t: TypeSummary | undefined = type, depth = 0; t && depth < 32; t = t.parentKey ? byKey.get(t.parentKey) : undefined, depth++) {
    if (t.key === root) return true;
  }
  return false;
}

/** Concrete work item types that are, or derive from, a root type: the root first, then the others by name. */
function typesUnder(types: readonly TypeSummary[], root: string): TypeSummary[] {
  const byKey = new Map(types.map((t) => [t.key, t]));
  return types
    .filter((t) => t.family === "WorkItem" && !t.isAbstract && descendsFrom(byKey, t, root))
    .sort((a, b) => Number(b.key === root) - Number(a.key === root) || a.name.localeCompare(b.name));
}

/** The types a catalog item's requests can be created as. */
export function requestTypes(types: readonly TypeSummary[]): TypeSummary[] {
  return typesUnder(types, "service_request");
}

/**
 * What the portal offers: concrete work item types under Incident and Service Request, including types admins
 * derived from them. The server still decides whether the caller may create each one.
 */
export function portalCatalog(types: readonly TypeSummary[]): CatalogSection[] {
  return sections
    .map((s) => ({ title: s.title, description: s.description, types: typesUnder(types, s.root) }))
    .filter((s) => s.types.length > 0);
}

/**
 * Staff can read work items beyond their own; everyone else (the Self-Service role) gets the portal as home.
 * This only picks the landing page and navigation; the API enforces every permission.
 */
export function isStaff(me: Me | undefined): boolean {
  return me?.permissions.some((p) => p.permission === "workitems.read" && p.scopes.some((s) => s !== "Own")) ?? false;
}

/** JSON Logic filter for items the person requested, without the tasks done to fulfil them. */
export function requestedByFilter(personId: string): string {
  return JSON.stringify({ and: [{ "==": [{ var: "requesterId" }, personId] }, { "!=": [{ var: "coreTypeKey" }, "task"] }] });
}
