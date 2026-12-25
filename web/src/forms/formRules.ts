import { createDefaultEvaluator, JsonLogicError, type JsonLogicEvaluator } from "@noetrum/expressions";
import type { Schemas } from "@/api/client";

export type Field = Schemas["FieldDto"];
export type Rule = Schemas["RuleDto"];

/** The record shape rule conditions see, matching the server: core fields at the root, admin fields under `ext`. */
export interface FormRecord {
  typeKey: string;
  title: string;
  description: string;
  priority: number | null;
  ext: Record<string, unknown>;
}

export interface FormEvaluation {
  /** Keys of extension fields that are required right now (static or required-when). */
  required: ReadonlySet<string>;
  /** Messages by path (`title`, `ext.<key>`, or `""` for record-level rules). */
  errors: Readonly<Record<string, string>>;
}

const defaultEvaluator = createDefaultEvaluator();

/** Same emptiness as the server: missing, null, empty string or empty list. */
export function isEmpty(value: unknown): boolean {
  return value === undefined || value === null || value === "" || (Array.isArray(value) && value.length === 0);
}

/**
 * Evaluates a condition the way the server does. If it can't be evaluated (for example it uses an
 * operator this client doesn't know), the caller's fail-closed value is used: required-when counts
 * as required and a validation rule counts as failed. The server re-checks everything on save.
 */
function passes(evaluator: JsonLogicEvaluator, condition: unknown, record: FormRecord, valueOnError: boolean): boolean {
  try {
    return evaluator.isTruthy(condition, { data: record });
  } catch (error) {
    if (error instanceof JsonLogicError) return valueOnError;
    throw error;
  }
}

/**
 * Live form state for a metadata-defined type: which fields are required and which messages to show.
 * Mirrors `RecordValidator` on the server for required, required-when and validation rules, so the
 * user sees the same outcome before submitting.
 */
export function evaluateForm(
  fields: readonly Field[],
  rules: readonly Rule[],
  record: FormRecord,
  evaluator: JsonLogicEvaluator = defaultEvaluator,
): FormEvaluation {
  const required = new Set<string>();
  const errors: Record<string, string> = {};

  if (record.title.trim().length === 0) errors.title = "Title is required.";

  for (const field of fields) {
    const isRequired = field.isRequired || (field.requiredWhen !== null && passes(evaluator, field.requiredWhen, record, true));
    if (isRequired) required.add(field.key);
    if (isRequired && isEmpty(record.ext[field.key])) errors[`ext.${field.key}`] = `${field.label} is required.`;
  }

  for (const rule of rules) {
    if (rule.kind !== "Validation") continue;
    const path = rule.fieldKey === null ? "" : `ext.${rule.fieldKey}`;
    if (!(path in errors) && !passes(evaluator, rule.condition, record, false)) errors[path] = rule.message;
  }

  return { required, errors };
}

/** Builds the API request, leaving out empty extension values so "not set" stays absent. */
export function toCreateRequest(record: FormRecord): Schemas["CreateWorkItemRequest"] {
  const ext = Object.fromEntries(Object.entries(record.ext).filter(([, value]) => !isEmpty(value)));
  return {
    typeKey: record.typeKey,
    title: record.title.trim(),
    description: record.description.trim() === "" ? null : record.description,
    priority: record.priority,
    requesterId: null,
    assignmentGroupId: null,
    assigneeId: null,
    ext,
  };
}
