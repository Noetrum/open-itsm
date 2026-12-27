import type { Schemas } from "@/api/client";

type TypeSummary = Schemas["TypeSummaryDto"];
type Me = { permissions: readonly { permission: string }[] } | undefined;

/** Core types in the order people look for them; other roots come after. */
const roots = ["incident", "service_request", "problem", "change", "task"];

/** Whether to offer creating work items. Only shapes the UI; the server checks. */
export const canCreate = (me: Me) => me?.permissions.some((p) => p.permission === "workitems.create") ?? false;

function rank(byKey: ReadonlyMap<string, TypeSummary>, type: TypeSummary): number {
  for (let t: TypeSummary | undefined = type, depth = 0; t && depth < 32; t = t.parentKey ? byKey.get(t.parentKey) : undefined, depth++) {
    const at = roots.indexOf(t.key);
    if (at >= 0) return at;
  }
  return roots.length;
}

/** The work item types staff can raise: each core type, followed by the types administrators derived from it. */
export function creatableTypes(types: readonly TypeSummary[]): TypeSummary[] {
  const byKey = new Map(types.map((t) => [t.key, t]));
  return types
    .filter((t) => t.family === "WorkItem" && !t.isAbstract)
    .sort((a, b) => rank(byKey, a) - rank(byKey, b) || Number(b.key === roots[rank(byKey, b)]) - Number(a.key === roots[rank(byKey, a)]) || a.name.localeCompare(b.name));
}
