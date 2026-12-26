import type { Schemas } from "@/api/client";

export type TypeSummary = Schemas["TypeSummaryDto"];
type Me = Schemas["MeResponse"];

export interface CatalogSection {
  title: string;
  description: string;
  types: TypeSummary[];
}

const sections: readonly { root: string; title: string; description: string }[] = [
  { root: "incident", title: "Report an issue", description: "Something is broken or not working as it should." },
  { root: "service_request", title: "Request something", description: "Ask for access, equipment or a service." },
];

/**
 * What the portal offers: concrete work item types under Incident and Service Request, including types admins
 * derived from them. The server still decides whether the caller may create each one.
 */
export function portalCatalog(types: readonly TypeSummary[]): CatalogSection[] {
  const byKey = new Map(types.map((t) => [t.key, t]));
  const descendsFrom = (type: TypeSummary, root: string) => {
    for (let t: TypeSummary | undefined = type, depth = 0; t && depth < 32; t = t.parentKey ? byKey.get(t.parentKey) : undefined, depth++) {
      if (t.key === root) return true;
    }
    return false;
  };
  return sections
    .map((s) => ({
      title: s.title,
      description: s.description,
      types: types
        .filter((t) => t.family === "WorkItem" && !t.isAbstract && descendsFrom(t, s.root))
        // The root type first, then derived types by name.
        .sort((a, b) => Number(b.key === s.root) - Number(a.key === s.root) || a.name.localeCompare(b.name)),
    }))
    .filter((s) => s.types.length > 0);
}

/**
 * Staff can read work items beyond their own; everyone else (the Self-Service role) gets the portal as home.
 * This only picks the landing page and navigation; the API enforces every permission.
 */
export function isStaff(me: Me | undefined): boolean {
  return me?.permissions.some((p) => p.permission === "workitems.read" && p.scopes.some((s) => s !== "Own")) ?? false;
}

/** JSON Logic filter for items the person requested. */
export function requestedByFilter(personId: string): string {
  return JSON.stringify({ "==": [{ var: "requesterId" }, personId] });
}
