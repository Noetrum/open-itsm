import { stateCategories } from "@/routes/filters";
import { t } from "@/i18n/i18n";

/** What the work item list can be narrowed by from the page. Empty strings mean "any". */
export type ViewCriteria = {
  stateCategory: string;
  priority: string;
  coreType: string;
  assignee: "" | "me" | "unassigned";
  updated: string;
};

export const emptyCriteria: ViewCriteria = { stateCategory: "", priority: "", coreType: "", assignee: "", updated: "" };

/** When items last changed, relative to now: the server resolves "ago" each time the list runs. */
export const updatedOptions = [
  { key: "day", label: t("In the last day"), condition: { ">=": [{ var: "updatedAt" }, { ago: [1, "days"] }] } },
  { key: "week", label: t("In the last week"), condition: { ">=": [{ var: "updatedAt" }, { ago: [7, "days"] }] } },
  { key: "stale3", label: t("Not for 3 days"), condition: { "<": [{ var: "updatedAt" }, { ago: [3, "days"] }] } },
  { key: "stale7", label: t("Not for a week"), condition: { "<": [{ var: "updatedAt" }, { ago: [7, "days"] }] } },
] as const;

export const coreTypeOptions = [
  { key: "incident", label: t("Incidents") },
  { key: "service_request", label: t("Service requests") },
  { key: "problem", label: t("Problems") },
  { key: "change", label: t("Changes") },
] as const;

export const priorities = ["1", "2", "3", "4", "5"] as const;

/** Server limit on saved view names (SavedView.NameMaxLength). */
export const viewNameMaxLength = 100;

/** Matches everything; the server needs some filter on a saved view. */
const matchAll = true;

type Condition = Record<string, unknown[]>;

/**
 * JSON Logic for the list's filter parameter. The server translates it to SQL inside the caller's row-level access,
 * so this only narrows what they could see anyway. "Assigned to me" stores the person's id: views are personal.
 */
export function buildFilter(criteria: ViewCriteria, meId: string | undefined): string | undefined {
  const conditions: Condition[] = [];
  if (criteria.stateCategory) conditions.push({ "==": [{ var: "stateCategory" }, criteria.stateCategory] });
  if (criteria.priority) conditions.push({ "==": [{ var: "priority" }, Number(criteria.priority)] });
  if (criteria.coreType) conditions.push({ "==": [{ var: "coreTypeKey" }, criteria.coreType] });
  if (criteria.assignee === "unassigned") conditions.push({ "==": [{ var: "assigneeId" }, null] });
  if (criteria.assignee === "me" && meId) conditions.push({ "==": [{ var: "assigneeId" }, meId] });
  const updated = updatedOptions.find((o) => o.key === criteria.updated);
  if (updated) conditions.push(updated.condition as unknown as Condition);
  if (conditions.length === 0) return undefined;
  return JSON.stringify(conditions.length === 1 ? conditions[0] : { and: conditions });
}

/** The filter to save: views need one even when nothing is narrowed. */
export function filterToSave(criteria: ViewCriteria, meId: string | undefined): string {
  return buildFilter(criteria, meId) ?? JSON.stringify(matchAll);
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}

/** Reads one `{"==": [{"var": field}, value]}` condition into the criteria; false if it isn't one this page builds. */
function readCondition(condition: unknown, criteria: ViewCriteria, meId: string | undefined): boolean {
  if (!isRecord(condition)) return false;
  const updated = updatedOptions.find((o) => JSON.stringify(o.condition) === JSON.stringify(condition));
  if (updated) {
    criteria.updated = updated.key;
    return true;
  }
  const operands = condition["=="];
  if (Object.keys(condition).length !== 1 || !Array.isArray(operands) || operands.length !== 2) return false;
  const [left, value] = operands as [unknown, unknown];
  if (!isRecord(left) || typeof left.var !== "string") return false;
  switch (left.var) {
    case "stateCategory":
      if (typeof value !== "string" || !(stateCategories as readonly string[]).includes(value)) return false;
      criteria.stateCategory = value;
      return true;
    case "priority":
      if (typeof value !== "number" || !(priorities as readonly string[]).includes(String(value))) return false;
      criteria.priority = String(value);
      return true;
    case "coreTypeKey":
      if (typeof value !== "string" || !coreTypeOptions.some((o) => o.key === value)) return false;
      criteria.coreType = value;
      return true;
    case "assigneeId":
      if (value === null) criteria.assignee = "unassigned";
      else if (value === meId) criteria.assignee = "me";
      else return false;
      return true;
    default:
      return false;
  }
}

/**
 * The criteria a saved filter stands for, or null when the page can't show it (a view made through the API with
 * other fields or operators). Such views still run as saved.
 */
export function parseFilter(filter: string, meId: string | undefined): ViewCriteria | null {
  let rule: unknown;
  try {
    rule = JSON.parse(filter);
  } catch {
    return null;
  }

  const criteria = { ...emptyCriteria };
  if (rule === matchAll) return criteria;
  const conditions = isRecord(rule) && Object.keys(rule).length === 1 && Array.isArray(rule.and) ? (rule.and as unknown[]) : [rule];
  // Each control holds one value, so two conditions on one field can't be shown.
  const fields = conditions.map((c) => {
    const operands = isRecord(c) ? Object.values(c)[0] : undefined;
    return Array.isArray(operands) && isRecord(operands[0]) ? operands[0].var : undefined;
  });
  if (new Set(fields).size !== fields.length) return null;
  return conditions.every((c) => readCondition(c, criteria, meId)) ? criteria : null;
}
