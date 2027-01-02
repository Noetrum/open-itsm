import type { ApprovalPolicyRequest, ApprovalPolicyStage, ApproverSource } from "@/api/queries";
import { locale, t } from "@/i18n/i18n";

// Matches the server: 2-63 lowercase letters, digits and underscores, starting with a letter.
const keyPattern = /^[a-z][a-z0-9_]{1,62}$/;
// Matches the server: a hyphen or underscore, then up to 29 lowercase letters, digits, hyphens and underscores.
const suffixPattern = /^[-_][a-z0-9_-]{1,29}$/;
const uuidPattern = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export const maxStages = 5;
export const nameMaxLength = 100;
export const descriptionMaxLength = 1000;

/** The suffix new team stages start with, so only each team's approvers group decides (least privilege). */
export const defaultApproverGroupSuffix = "-approvers";

export const sources: readonly { value: ApproverSource; label: string }[] = [
  { value: "TeamApprovers", label: t("The team's approvers group") },
  { value: "AssignmentGroup", label: t("Anyone in the assignment group") },
  { value: "RequesterManager", label: t("The requester's manager") },
  { value: "Group", label: t("A named group") },
  { value: "Person", label: t("One person") },
];

/** A stage as the form edits it: every source's input is kept, so switching source back and forth loses nothing. */
export interface StageRow {
  key: string;
  name: string;
  source: ApproverSource;
  groupKey: string;
  personId: string;
  /** For TeamApprovers stages: approvers are the members of the group keyed team key + this. */
  approverGroupSuffix: string;
}

export function toRows(stages: readonly ApprovalPolicyStage[]): StageRow[] {
  return stages.map((s) => ({
    key: s.key,
    name: s.name,
    source: s.source,
    groupKey: s.groupKey ?? "",
    personId: s.personId ?? "",
    approverGroupSuffix: s.approverGroupSuffix ?? defaultApproverGroupSuffix,
  }));
}

/** A blank stage with a key no other stage uses. */
export function newStage(rows: readonly StageRow[]): StageRow {
  let n = rows.length + 1;
  while (rows.some((r) => r.key === `stage_${n}`)) n++;
  return { key: `stage_${n}`, name: "", source: "Group", groupKey: "", personId: "", approverGroupSuffix: defaultApproverGroupSuffix };
}

/** Moves the stage at `index` up (-1) or down (+1); out-of-range moves return the rows unchanged. */
export function moveStage(rows: readonly StageRow[], index: number, delta: -1 | 1): StageRow[] {
  const target = index + delta;
  if (index < 0 || index >= rows.length || target < 0 || target >= rows.length) return [...rows];
  return rows.map((row, i) => (i === index ? rows[target] : i === target ? rows[index] : row) as StageRow);
}

/** Who approves a stage, in words. Sources added later are shown by name. */
export function describeStage(
  stage: Pick<ApprovalPolicyStage, "source" | "groupKey" | "personId" | "approverGroupSuffix">,
  groupNames?: ReadonlyMap<string, string>,
): string {
  switch (stage.source) {
    case "TeamApprovers":
      return t("Members of the assignment group's approvers group (its key + '{suffix}')", { suffix: stage.approverGroupSuffix ?? "" });
    case "AssignmentGroup":
      return t("Members of the item's assignment group");
    case "RequesterManager":
      return t("The manager of the person it's for");
    case "Group":
      if (!stage.groupKey) return t("Members of a group");
      return t("Members of {name}", { name: groupNames?.get(stage.groupKey) ?? t("group '{key}'", { key: stage.groupKey }) });
    case "Person":
      return t("One named person");
    default:
      return String(stage.source);
  }
}

/** What a policy covers: changes of one type, or requests for the catalog items that name it. */
export type PolicyCoreType = "change" | "service_request";

export interface PolicyInput {
  coreTypeKey: PolicyCoreType;
  key: string;
  name: string;
  description: string;
  changeType: string;
  isActive: boolean;
  stages: readonly StageRow[];
}

function stageError(stage: StageRow, position: number): string | null {
  if (!keyPattern.test(stage.key)) return t("Stage {position}: the key must be 2 to 63 lowercase letters, digits and underscores, starting with a letter.", { position });
  if (stage.name.trim() === "") return t("Stage {position}: give it a name.", { position });
  if (stage.name.trim().length > nameMaxLength) return t("Stage {position}: the name can be at most {max} characters.", { position, max: nameMaxLength });
  if (stage.source === "Group" && stage.groupKey.trim() === "") return t("Stage {position}: choose the approving group.", { position });
  if (stage.source === "Person" && !uuidPattern.test(stage.personId.trim())) return t("Stage {position}: choose the approving person.", { position });
  if (stage.source === "TeamApprovers" && !suffixPattern.test(stage.approverGroupSuffix.trim()))
    return t("Stage {position}: the approvers group suffix is a hyphen or underscore, then up to 29 lowercase letters, digits, hyphens and underscores, such as '{suffix}'.", { position, suffix: defaultApproverGroupSuffix });
  return null;
}

/** The request to send, or the first problem to fix. Mirrors the server's checks; the server has the last word. */
export function buildApprovalPolicyRequest(input: PolicyInput): { request: ApprovalPolicyRequest } | { error: string } {
  if (!keyPattern.test(input.key)) return { error: t("The key must be 2 to 63 lowercase letters, digits and underscores, starting with a letter.") };
  if (input.name.trim() === "") return { error: t("Give the policy a name.") };
  if (input.name.trim().length > nameMaxLength) return { error: t("The name can be at most {max} characters.", { max: nameMaxLength }) };
  if (input.description.length > descriptionMaxLength) return { error: t("The description can be at most {max} characters.", { max: descriptionMaxLength.toLocaleString(locale()) }) };
  if (input.coreTypeKey === "change" && input.changeType === "") return { error: t("Choose the change type the policy covers.") };
  if (input.stages.length === 0) return { error: t("Add at least one stage. What needs no approval needs no policy.") };
  if (input.stages.length > maxStages) return { error: t("A policy can have at most {max} stages.", { max: maxStages }) };

  for (const [i, stage] of input.stages.entries()) {
    const problem = stageError(stage, i + 1);
    if (problem) return { error: problem };
  }
  if (new Set(input.stages.map((s) => s.key)).size !== input.stages.length) return { error: t("Each stage needs its own key.") };

  return {
    request: {
      key: input.key,
      name: input.name.trim(),
      description: input.description.trim() === "" ? null : input.description.trim(),
      coreTypeKey: input.coreTypeKey,
      changeType: input.coreTypeKey === "change" ? input.changeType : null,
      isActive: input.isActive,
      // Send only what the source uses.
      stages: input.stages.map((s) => ({
        key: s.key,
        name: s.name.trim(),
        source: s.source,
        groupKey: s.source === "Group" ? s.groupKey.trim() : null,
        personId: s.source === "Person" ? s.personId.trim() : null,
        approverGroupSuffix: s.source === "TeamApprovers" ? s.approverGroupSuffix.trim() : null,
      })),
    },
  };
}
