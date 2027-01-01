import { createDefaultEvaluator, deepEquals, type JsonLogicEvaluator } from "@noetrum/expressions";
import type { Schemas } from "@/api/client";
import { evaluateFormState, isEmpty, prepareRecord, type JsonRecord } from "./ruleEngine";
import { t } from "@/i18n/i18n";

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
  const result = evaluateRecord(fields, rules, { ...record }, null, evaluator);
  if (record.title.trim().length > 0) return result;
  return { ...result, errors: { ...result.errors, title: t("Title is required.") } };
}

/**
 * Live form state for any record of a metadata-defined type (a work item, a configuration item), with
 * `previous` holding the saved record when editing so read-only fields keep their stored values.
 */
export function evaluateRecord(
  fields: readonly Field[],
  rules: readonly Rule[],
  record: JsonRecord,
  previous: JsonRecord | null = null,
  evaluator: JsonLogicEvaluator = defaultEvaluator,
): FormEvaluation {
  const formRules = rules.filter((r) => r.kind !== "SetFields");
  const prepared = prepareRecord(fields, formRules, { ...record }, previous, evaluator);
  const state = evaluateFormState(fields, formRules, prepared.record, previous, evaluator);

  const errors: Record<string, string> = {};
  for (const error of prepared.errors) {
    if (!(error.path in errors)) errors[error.path] = error.message;
  }

  return {
    required: state.required,
    readOnly: state.readOnly,
    hidden: state.hidden,
    allowedOptions: state.allowedOptions,
    ext: (prepared.record.ext ?? {}) as Record<string, unknown>,
    errors,
  };
}

/**
 * Drops the values of fields the form is hiding, so a value typed before a field was hidden isn't
 * submitted. Nothing is stored yet on create, so leaving a value out can't change saved data.
 */
export function withoutHidden(record: FormRecord, hidden: ReadonlySet<string>): FormRecord {
  return { ...record, ext: Object.fromEntries(Object.entries(record.ext).filter(([key]) => !hidden.has(key))) };
}

/**
 * Builds a JSON Merge Patch for an edit form: only what the user changed, with `null` clearing a
 * visible field. Hidden fields are left out entirely, never nulled, so their stored values are kept.
 */
export function toUpdatePatch(previous: FormRecord, record: FormRecord, hidden: ReadonlySet<string>): Record<string, unknown> {
  const patch: Record<string, unknown> = {};
  if (record.title.trim() !== previous.title.trim()) patch.title = record.title.trim();
  if (record.description.trim() !== previous.description.trim()) patch.description = record.description.trim() === "" ? null : record.description;
  if (record.priority !== previous.priority && record.priority !== null) patch.priority = record.priority;

  const ext: Record<string, unknown> = {};
  for (const key of new Set([...Object.keys(previous.ext), ...Object.keys(record.ext)])) {
    if (hidden.has(key)) continue;
    const before = isEmpty(previous.ext[key]) ? null : previous.ext[key];
    const after = isEmpty(record.ext[key]) ? null : record.ext[key];
    if (!deepEquals(before, after)) ext[key] = after;
  }
  if (Object.keys(ext).length > 0) patch.ext = ext;
  return patch;
}

/**
 * Builds the API request, leaving out empty extension and ITIL values so "not set" stays absent.
 * ITIL values (category, impact and so on) go at the root, as the API expects.
 */
export function toCreateRequest(record: FormRecord, itil: Readonly<Record<string, string | number | boolean | null>> = {}): Schemas["CreateWorkItemRequest"] {
  const ext = Object.fromEntries(Object.entries(record.ext).filter(([, value]) => !isEmpty(value)));
  const itilSet = Object.fromEntries(Object.entries(itil).filter(([, value]) => !isEmpty(value)));
  return {
    ...itilSet,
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

/**
 * The values to offer: active choices (narrowed by an allowed-options rule, if one applies), plus whatever
 * the record already holds even if it's inactive or no longer allowed, so the current value stays visible
 * and the error next to it makes sense. Labels come from the field's value list; unknown keys show as-is.
 */
export function choicesFor(field: Field, value: unknown, allowed?: readonly string[]): { key: string; label: string }[] {
  const all = field.choices.length > 0 ? field.choices : field.options.map((o) => ({ key: o, label: o, isActive: true }));
  const offered = all.filter((c) => c.isActive && (allowed === undefined || allowed.includes(c.key)));
  const held = (Array.isArray(value) ? value : [value]).filter((v): v is string => typeof v === "string" && v !== "");
  const extra = held
    .filter((key) => !offered.some((c) => c.key === key))
    .map((key) => all.find((c) => c.key === key) ?? { key, label: key });
  return [...offered, ...extra].map(({ key, label }) => ({ key, label }));
}
