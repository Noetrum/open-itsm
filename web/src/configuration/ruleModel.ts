import type { ResolvedType } from "@/api/client";
import type { AddRuleRequest, RuleKind } from "@/api/configuration";
import type { PatchDialect } from "@/workItemCommands/patchRows";
import { editableFields, type WorkItemField } from "@/workItems/fieldCatalog";
import { isKey, keyRule } from "./keys";
import { isChoice } from "./typeModel";

export type Rule = ResolvedType["rules"][number];

export const ruleLimits = { message: 500, assignments: 20 } as const;

interface KindInfo {
  label: string;
  /** What the rule does, shown under the kind. */
  effect: string;
  /** What having no condition means, for kinds where one is optional. */
  always: string;
}

export const ruleKinds: Readonly<Record<RuleKind, KindInfo>> = {
  Validation: { label: "Check before saving", effect: "The record can only be saved while the conditions hold; otherwise people see the message.", always: "Add the conditions a record must meet." },
  Default: { label: "Default value", effect: "Fills the field on new records when it's empty.", always: "No conditions: every new record gets the default." },
  Calculated: { label: "Calculated value", effect: "The field always has this value; people can't change it.", always: "No conditions: the field is always calculated." },
  ReadOnly: { label: "Read-only", effect: "People can't change the field while the conditions hold.", always: "No conditions: people can never change the field." },
  Visible: { label: "Show only when", effect: "Forms show the field only while the conditions hold. It isn't a way to keep the value secret.", always: "Add the conditions under which the field is shown." },
  AllowedOptions: { label: "Limit the options", effect: "The field accepts only the options ticked while the conditions hold.", always: "No conditions: the options are always limited." },
  SetFields: { label: "Set fields on save", effect: "Sets fields whenever a record is saved while the conditions hold.", always: "No conditions: the fields are set on every save." },
};

/** Names a kind of rule; the API may gain ones this version doesn't know. */
export const ruleKindLabel = (kind: string) => (ruleKinds as Readonly<Record<string, KindInfo>>)[kind]?.label ?? kind;

export const needsCondition = (kind: RuleKind) => kind === "Validation" || kind === "Visible";
export const hasValue = (kind: RuleKind) => kind === "Default" || kind === "Calculated";

/** Fields a rule of this kind may be about: only fields added by administrators, and choice fields for their options. */
export const fieldsFor = (kind: RuleKind, type: Pick<ResolvedType, "fields">) => (kind === "AllowedOptions" ? type.fields.filter((f) => isChoice(f.type)) : type.fields);

export const isExpression = (value: unknown) => typeof value === "object" && value !== null && !Array.isArray(value);

export interface RuleInput {
  ruleKey: string;
  kind: RuleKind;
  condition: Record<string, unknown> | null;
  /** False while the condition is edited as JSON that doesn't parse. */
  conditionValid: boolean;
  message: string;
  fieldKey: string;
  priority: string;
  /** The default or calculated value; undefined when there's none yet. */
  value: unknown;
  valueError?: string;
  /** What a set-fields rule sets, as JSON: paths such as ext.site to values or expressions. */
  assignments: string;
  /** The field still waiting for a value in the builder. */
  waiting: string | null;
  allowedOptions: readonly string[];
}

export const toRuleInput = (rule?: Rule): RuleInput => ({
  ruleKey: rule?.ruleKey ?? "",
  kind: rule?.kind ?? "Validation",
  condition: (rule?.condition as Record<string, unknown> | null | undefined) ?? null,
  conditionValid: true,
  message: rule?.message ?? "",
  fieldKey: rule?.fieldKey ?? "",
  priority: String(rule?.priority ?? 0),
  value: rule?.value ?? undefined,
  assignments: JSON.stringify(rule?.assignments ?? {}, null, 2),
  waiting: null,
  allowedOptions: rule?.allowedOptions ?? [],
});

function parseObject(text: string): Record<string, unknown> | undefined {
  try {
    const value: unknown = JSON.parse(text);
    return isExpression(value) ? (value as Record<string, unknown>) : undefined;
  } catch {
    return undefined;
  }
}

/** The request, or messages by the server's field names. Only what suits the kind of rule is sent. */
export function buildRule(input: RuleInput): { rule: AddRuleRequest } | { errors: Record<string, string> } {
  const { kind } = input;
  const errors: Record<string, string> = {};
  if (!isKey(input.ruleKey)) errors.ruleKey = keyRule;
  if (!input.conditionValid) errors.condition = "The condition isn't valid JSON.";
  else if (needsCondition(kind) && input.condition === null) errors.condition = "Add a condition.";
  if (kind === "Validation" && input.message.trim() === "") errors.message = "Enter the message people see.";
  if (kind !== "Validation" && kind !== "SetFields" && input.fieldKey === "") errors.fieldKey = "Choose a field.";
  if (hasValue(kind)) {
    if (input.valueError) errors.value = input.valueError;
    else if (input.value === undefined || input.value === null) errors.value = "Enter a value.";
  }
  const assignments = kind === "SetFields" ? parseObject(input.assignments) : undefined;
  if (kind === "SetFields") {
    const count = Object.keys(assignments ?? {}).length;
    if (assignments === undefined) errors.assignments = "Enter a JSON object of fields to set.";
    else if (input.waiting) errors.assignments = `Choose a value for ${input.waiting}, or remove it.`;
    else if (count === 0) errors.assignments = "Add at least one field.";
    else if (count > ruleLimits.assignments) errors.assignments = `A rule can set at most ${ruleLimits.assignments} fields.`;
  }
  if (kind === "AllowedOptions" && input.allowedOptions.length === 0) errors.allowedOptions = "Tick at least one option.";
  const priority = Number(input.priority.trim() || "0");
  if (!Number.isInteger(priority)) errors.priority = "Enter a whole number.";
  if (Object.keys(errors).length > 0) return { errors };
  return {
    rule: {
      ruleKey: input.ruleKey,
      kind,
      condition: input.condition,
      message: kind === "Validation" ? input.message.trim() : null,
      fieldKey: kind === "SetFields" ? null : input.fieldKey || null,
      priority,
      isDisabled: false,
      value: hasValue(kind) ? (input.value as AddRuleRequest["value"]) : null,
      assignments: assignments ?? null,
      allowedOptions: kind === "AllowedOptions" ? [...input.allowedOptions] : null,
    },
  };
}

/** Switches an inherited rule off for one type and the types derived from it. */
export const switchOff = (rule: Pick<Rule, "ruleKey" | "kind">): AddRuleRequest => ({
  ruleKey: rule.ruleKey, kind: rule.kind, isDisabled: true, condition: null, message: null, fieldKey: null, priority: 0, value: null, assignments: null, allowedOptions: null,
});

const text = (path: string, label: string, kind: WorkItemField["kind"], clearable: boolean): WorkItemField => ({ path, label, kind, choices: [], clearable });

/** What a set-fields rule may set: never the status, which only moves through the lifecycle. */
export const setFieldsDialect: PatchDialect = {
  fields: (type) => {
    const all = editableFields(type).filter((f) => f.path !== "status");
    return type.family === "WorkItem" ? [text("title", "Title", "text", false), text("description", "Description", "longText", true), ...all] : all.filter((f) => f.path.startsWith("ext."));
  },
  parse: (json) => {
    const patch = parseObject(json);
    return patch ? { patch } : { error: "Enter a JSON object of fields to set." };
  },
  toRows: (patch) => Object.entries(patch).map(([path, value]) => ({ path, value })),
  fromRows: (rows) => Object.fromEntries(rows.filter((r) => r.value !== undefined).map((r) => [r.path, r.value])),
  jsonLabel: "Fields to set",
  jsonHint: 'Name fields as in the API, with ext.<key> for your own. A value may be worked out from the record, such as {"cat": ["[VIP] ", {"var": "title"}]}.',
  hint: "To work a value out from the record, such as adding to its title, edit as JSON.",
  emptyText: "No fields yet.",
};

/** A rule in a few words, for the list. */
export function describeRule(rule: Rule, type: Pick<ResolvedType, "fields" | "coreFields">): string {
  const label = (path: string) => (path.startsWith("ext.") ? type.fields.find((f) => `ext.${f.key}` === path)?.label : type.coreFields.find((f) => f.path === path)?.label) ?? path;
  const field = rule.fieldKey ? label(`ext.${rule.fieldKey}`) : "";
  const value = isExpression(rule.value) ? "a formula" : Array.isArray(rule.value) ? rule.value.join(", ") : typeof rule.value === "boolean" ? (rule.value ? "Yes" : "No") : String(rule.value);
  switch (rule.kind) {
    case "Validation":
      return rule.message ?? "";
    case "Default":
      return `${field} starts as ${value}`;
    case "Calculated":
      return isExpression(rule.value) ? `${field} is worked out by a formula` : `${field} is always ${value}`;
    case "AllowedOptions":
      return `${field}: ${rule.allowedOptions.join(", ")}`;
    case "SetFields":
      return `Sets ${Object.keys(rule.assignments ?? {}).map(label).join(", ")}`;
    default:
      return field;
  }
}

/** A made-up record to try rules on, with the type's own fields left for the administrator to fill in. */
export function sampleRecord(type: Pick<ResolvedType, "key" | "family" | "fields" | "lifecycle">): string {
  const ext = Object.fromEntries(type.fields.map((f) => [f.key, null]));
  const record =
    type.family === "WorkItem"
      ? { typeKey: type.key, title: "Sample", description: null, priority: 3, status: type.lifecycle?.initialStatus ?? null, assignmentGroupId: null, assigneeId: null, ext }
      : type.family === "ConfigurationItem"
        ? { typeKey: type.key, name: "Sample", description: null, status: "Active", ownerGroupId: null, ext }
        : { typeKey: type.key, ext };
  return JSON.stringify(record, null, 2);
}

export { parseObject };
