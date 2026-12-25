import type { Schemas } from "@/api/client";
import type { AutomationRuleRequest } from "@/api/queries";
import { fromDraft, type ActionDraft, type AutomationAction } from "./actionModel";
import type { Condition } from "./ConditionBuilder";

export const triggerOptions = [
  { key: "workitem.created", label: "Created" },
  { key: "workitem.updated", label: "Updated" },
  { key: "workitem.state_changed", label: "Status changed" },
] as const;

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
}): { request: AutomationRuleRequest } | { error: string } {
  if (!keyPattern.test(state.key)) return { error: "Key must be 2-63 characters: lowercase letters, digits and underscores, starting with a letter." };
  if (state.name.trim() === "") return { error: "Name is required." };
  if (state.typeKey.trim() === "") return { error: "Type is required." };
  if (state.triggers.length === 0) return { error: "Choose at least one trigger." };
  if (!state.conditionValid) return { error: "Fix the condition first." };
  if (state.drafts.length === 0) return { error: "Add at least one action." };
  const actions: AutomationAction[] = [];
  for (const [i, draft] of state.drafts.entries()) {
    const result = fromDraft(draft);
    if ("error" in result) return { error: `Action ${i + 1}: ${result.error}` };
    actions.push(result.action);
  }
  const order = state.order.trim() === "" ? 0 : Number(state.order);
  if (!Number.isInteger(order)) return { error: "Order must be a whole number." };
  return {
    request: {
      key: state.key,
      name: state.name.trim(),
      description: state.description.trim() === "" ? null : state.description.trim(),
      typeKey: state.typeKey.trim(),
      triggers: [...state.triggers],
      condition: state.condition as Schemas["JsonObject"] | null,
      actions,
      isEnabled: state.isEnabled,
      order,
    },
  };
}

/** A sample work-item record for the tester, in the shape rule conditions see. */
export function sampleRecord(typeKey: string, status: string | undefined): string {
  return JSON.stringify(
    { typeKey, title: "Sample item", description: "", priority: 3, status: status ?? "new", stateCategory: "New", assignmentGroupId: null, assigneeId: null, ext: {} },
    null,
    2,
  );
}
