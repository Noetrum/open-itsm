import type { WorkItemRelation, WorkItemRelationKind } from "@/api/queries";
import { t } from "@/i18n/i18n";

const phrases: Record<string, { outgoing: string; incoming: string }> = {
  CausedBy: { outgoing: t("Caused by"), incoming: t("Causes") },
  FixedBy: { outgoing: t("Fixed by"), incoming: t("Fixes") },
  DuplicateOf: { outgoing: t("Duplicate of"), incoming: t("Duplicated by") },
  RelatedTo: { outgoing: t("Related to"), incoming: t("Related to") },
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
  if (coreTypeKey === "incident") kinds.push({ kind: "CausedBy", label: t("Caused by problem"), targetCoreType: "problem" });
  if (coreTypeKey === "incident" || coreTypeKey === "problem") kinds.push({ kind: "FixedBy", label: t("Fixed by change"), targetCoreType: "change" });
  kinds.push({ kind: "DuplicateOf", label: t("Duplicate of"), targetCoreType: coreTypeKey }, { kind: "RelatedTo", label: t("Related to") });
  return kinds;
}
