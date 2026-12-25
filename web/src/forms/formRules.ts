import { createDefaultEvaluator, type JsonLogicEvaluator } from "@noetrum/expressions";
import type { Schemas } from "@/api/client";
import { evaluateFormState, isEmpty, prepareRecord } from "./ruleEngine";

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
  /** Keys of extension fields the user can't change (read-only rules and calculated fields). */
  readOnly: ReadonlySet<string>;
  /** Keys of extension fields to hide. */
  hidden: ReadonlySet<string>;
  /** Choice fields restricted by an allowed-options rule, with the options currently allowed. */
  allowedOptions: ReadonlyMap<string, readonly string[]>;
  /** Extension values to display: the user's input plus defaults and calculated values. */
  ext: Readonly<Record<string, unknown>>;
  /** Messages by path (`title`, `ext.<key>`, or `""` for record-level rules); the first per path. */
  errors: Readonly<Record<string, string>>;
}

const defaultEvaluator = createDefaultEvaluator();

export { isEmpty };

/**
 * Live form state for a metadata-defined type, computed by the same rule engine the server runs
 * (see `ruleEngine.ts`). Set-fields rules are left to the server: they run on save, and the saved
 * record shows their effect. The server re-checks everything.
 */
export function evaluateForm(
  fields: readonly Field[],
  rules: readonly Rule[],
  record: FormRecord,
  evaluator: JsonLogicEvaluator = defaultEvaluator,
): FormEvaluation {
  const formRules = rules.filter((r) => r.kind !== "SetFields");
  const prepared = prepareRecord(fields, formRules, { ...record }, null, evaluator);
  const state = evaluateFormState(fields, formRules, prepared.record, null, evaluator);

  const errors: Record<string, string> = {};
  if (record.title.trim().length === 0) errors.title = "Title is required.";
  for (const error of prepared.errors) {
    if (!(error.path in errors)) errors[error.path] = error.message;
  }

  return {
    required: state.required,
    readOnly: state.readOnly,
    hidden: state.hidden,
    allowedOptions: state.allowedOptions,
    ext: prepared.record.ext as Record<string, unknown>,
    errors,
  };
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
