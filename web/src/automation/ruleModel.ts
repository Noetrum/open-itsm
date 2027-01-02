import type { Schemas } from "@/api/client";
import type { AutomationRuleRequest } from "@/api/queries";
import { fromDraft, type ActionDraft, type AutomationAction } from "./actionModel";
import type { Condition } from "./ConditionBuilder";
import { t } from "@/i18n/i18n";

export const triggerOptions = [
  { key: "workitem.created", label: t("Created") },
  { key: "workitem.updated", label: t("Updated") },
  { key: "workitem.state_changed", label: t("Status changed") },
] as const;

/** What starts a rule or its run, as people read it. Ones added later are shown as they are. */
export const triggerName = (key: string): string => (key === scheduleTrigger || key === "automation.scheduled" ? t("Schedule") : (triggerOptions.find((o) => o.key === key)?.label ?? key));

/** The trigger of rules that run on a schedule instead of reacting to changes. */
export const scheduleTrigger = "schedule";

// Matches the server (AutomationRuleService.MinScheduleMinutes and MaxScheduleMinutes).
export const minScheduleMinutes = 15;
export const maxScheduleMinutes = 10080;
/** Longest repeat interval (30 days), as the server allows. */
export const maxRepeatMinutes = 43200;

/** A starting filter: items untouched for three days that aren't resolved or closed. */
export const exampleScheduleFilter = JSON.stringify(
  { and: [{ "<": [{ var: "updatedAt" }, { ago: [3, "days"] }] }, { in: [{ var: "stateCategory" }, ["New", "Active", "Pending"]] }] },
  null,
  2,
);

// Matches the server: 2-63 characters.
const keyPattern = /^[a-z][a-z0-9_]{1,62}$/;

/** The rule's request, or the first problem that stops it being sent. */
export function buildRequest(state: {
  key: string;
  name: string;
  description: string;
  typeKey: string;
  triggers: readonly string[];
  isEnabled: boolean;
  order: string;
  condition: Condition;
  conditionValid: boolean;
  drafts: readonly ActionDraft[];
  /** Set for scheduled rules. */
  schedule?: ScheduleInput | null;
}): { request: AutomationRuleRequest } | { error: string } {
  if (!keyPattern.test(state.key)) return { error: t("Key must be 2-63 characters: lowercase letters, digits and underscores, starting with a letter.") };
  if (state.name.trim() === "") return { error: t("Name is required.") };
  if (state.typeKey.trim() === "") return { error: t("Type is required.") };
  const schedule = state.schedule ? parseSchedule(state.schedule) : undefined;
  if (schedule && "error" in schedule) return { error: schedule.error };
  if (!schedule && state.triggers.length === 0) return { error: t("Choose at least one trigger.") };
  if (!schedule && !state.conditionValid) return { error: t("Fix the condition first.") };
  if (state.drafts.length === 0) return { error: t("Add at least one action.") };
  const actions: AutomationAction[] = [];
  for (const [i, draft] of state.drafts.entries()) {
    const result = fromDraft(draft);
    if ("error" in result) return { error: t("Action {n}: {error}", { n: i + 1, error: result.error }) };
    actions.push(result.action);
  }
  const order = state.order.trim() === "" ? 0 : Number(state.order);
  if (!Number.isInteger(order)) return { error: t("Order must be a whole number.") };
  return {
    request: {
      key: state.key,
      name: state.name.trim(),
      description: state.description.trim() === "" ? null : state.description.trim(),
      typeKey: state.typeKey.trim(),
      triggers: schedule ? [scheduleTrigger] : [...state.triggers],
      // Scheduled rules choose items with their filter alone.
      condition: schedule ? null : (state.condition as Schemas["JsonObject"] | null),
      actions,
      isEnabled: state.isEnabled,
      order,
      ...(schedule ? { schedule: schedule.schedule } : {}),
    },
  };
}

interface ScheduleInput {
  everyMinutes: string;
  /** JSON Logic choosing the items, as text. */
  filter: string;
  /** What still stops the filter being used, such as a condition without a value. */
  filterError?: string;
  /** Empty acts once per item change. */
  repeatEveryMinutes?: string;
}

function parseSchedule(input: ScheduleInput): { schedule: Schemas["AutomationScheduleDto"] } | { error: string } {
  const everyMinutes = Number(input.everyMinutes);
  if (!Number.isInteger(everyMinutes) || everyMinutes < minScheduleMinutes || everyMinutes > maxScheduleMinutes) {
    return { error: t("Run every {min} to {max} minutes.", { min: minScheduleMinutes, max: maxScheduleMinutes }) };
  }
  const repeatText = input.repeatEveryMinutes?.trim() ?? "";
  const repeatEveryMinutes = repeatText === "" ? null : Number(repeatText);
  if (repeatEveryMinutes !== null && (!Number.isInteger(repeatEveryMinutes) || repeatEveryMinutes < everyMinutes || repeatEveryMinutes > maxRepeatMinutes)) {
    return { error: t("Repeat every {min} to {max} minutes (no more often than the rule runs), or leave it empty to act once per change.", { min: everyMinutes, max: maxRepeatMinutes }) };
  }
  if (input.filterError) return { error: t("Items to act on: {problem}", { problem: input.filterError }) };
  let filter: unknown;
  try {
    filter = JSON.parse(input.filter);
  } catch {
    filter = undefined;
  }
  // Acting on every item there is would hardly ever be meant, and the server refuses it.
  if (filter === true) return { error: t("Items to act on: add at least one condition.") };
  if (typeof filter !== "object" || filter === null || Array.isArray(filter)) return { error: t("The filter must be a JSON Logic object.") };
  return { schedule: { everyMinutes, filter: filter as Schemas["JsonObject"], repeatEveryMinutes } };
}

/** A sample work-item record for the tester, in the shape rule conditions see. */
export function sampleRecord(typeKey: string, status: string | undefined): string {
  return JSON.stringify(
    { typeKey, title: t("Sample item"), description: "", priority: 3, status: status ?? "new", stateCategory: "New", assignmentGroupId: null, assigneeId: null, ext: {} },
    null,
    2,
  );
}
