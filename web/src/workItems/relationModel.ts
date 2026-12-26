import type { WorkItemRelation, WorkItemRelationKind } from "@/api/queries";

const phrases: Record<string, { outgoing: string; incoming: string }> = {
  CausedBy: { outgoing: "Caused by", incoming: "Causes" },
  FixedBy: { outgoing: "Fixed by", incoming: "Fixes" },
  DuplicateOf: { outgoing: "Duplicate of", incoming: "Duplicated by" },
  RelatedTo: { outgoing: "Related to", incoming: "Related to" },
};

/** How a relation reads from this item, e.g. "Caused by" PRB000001. Unknown kinds (the list may grow) show by name. */
export function relationPhrase(relation: Pick<WorkItemRelation, "kind" | "direction">): string {
  const phrase = phrases[relation.kind];
  if (!phrase) return relation.kind;
  return relation.direction === "Incoming" ? phrase.incoming : phrase.outgoing;
}

/** The kinds this item can start, by its core type; the server checks the other end. */
export function kindsFrom(coreTypeKey: string): { kind: WorkItemRelationKind; label: string; targetCoreType?: string }[] {
  const kinds: { kind: WorkItemRelationKind; label: string; targetCoreType?: string }[] = [];
  if (coreTypeKey === "incident") kinds.push({ kind: "CausedBy", label: "Caused by problem", targetCoreType: "problem" });
  if (coreTypeKey === "incident" || coreTypeKey === "problem") kinds.push({ kind: "FixedBy", label: "Fixed by change", targetCoreType: "change" });
  kinds.push({ kind: "DuplicateOf", label: "Duplicate of", targetCoreType: coreTypeKey }, { kind: "RelatedTo", label: "Related to" });
  return kinds;
}
