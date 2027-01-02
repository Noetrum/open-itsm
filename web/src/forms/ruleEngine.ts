import { createDefaultEvaluator, deepEquals, JsonLogicError, type EvaluationContext, type JsonLogicEvaluator } from "@noetrum/expressions";
import { shipped, t } from "@/i18n/i18n";
import { refusal } from "@/i18n/refusals/refusals";

/**
 * The TypeScript twin of the server's `RuleEngine` (src/Modules/Noetrum.Modules.Metadata/Rules).
 * Forms use it to show defaults, calculated values and field state live; the server runs the same
 * rules again on save and is authoritative. The shared cases in `spec/rules` keep the two in step.
 *
 * Field type checks are server-only: this engine reports required, validation-rule, read-only,
 * allowed-option and rule-evaluation errors.
 */

/** The parts of a field definition the engine reads (a subset of the API's `FieldDto`). */
export interface EngineField {
  key: string;
  label?: string;
  type: string;
  options?: readonly string[];
  isRequired?: boolean;
  requiredWhen?: unknown;
}

/** The parts of an effective rule the engine reads (a subset of the API's `RuleDto`). */
export interface EngineRule {
  ruleKey: string;
  kind: string;
  condition?: unknown;
  message?: string | null;
  fieldKey?: string | null;
  value?: unknown;
  assignments?: Readonly<Record<string, unknown>> | null;
  allowedOptions?: readonly string[];
  priority?: number;
}

export type JsonRecord = Record<string, unknown>;

export interface RuleError {
  /** `ext.<key>`, a core field, or `""` for record-level errors. */
  path: string;
  code: "required" | "rule" | "read_only" | "option_not_allowed" | "rule_error" | "invalid_type";
  message: string;
  ruleKey: string | null;
}

export interface RuleApplication {
  ruleKey: string;
  path: string;
  previous: unknown;
  value: unknown;
}

export interface PreparedRecord {
  record: JsonRecord;
  errors: RuleError[];
  applied: RuleApplication[];
}

export interface FormState {
  required: ReadonlySet<string>;
  readOnly: ReadonlySet<string>;
  hidden: ReadonlySet<string>;
  allowedOptions: ReadonlyMap<string, readonly string[]>;
}

const defaultEvaluator = createDefaultEvaluator();

/** Same emptiness as the server: missing, null, empty string or empty list. */
export function isEmpty(value: unknown): boolean {
  return value === undefined || value === null || value === "" || (Array.isArray(value) && value.length === 0);
}

/** Effective order: priority, then rule key (ordinal), as the server resolves them. */
function ordered(rules: readonly EngineRule[], kind: string): EngineRule[] {
  return rules
    .filter((r) => r.kind === kind)
    .sort((a, b) => (a.priority ?? 0) - (b.priority ?? 0) || (a.ruleKey < b.ruleKey ? -1 : a.ruleKey > b.ruleKey ? 1 : 0));
}

function holds(evaluator: JsonLogicEvaluator, rule: EngineRule, context: EvaluationContext, valueOnError: boolean): boolean {
  if (rule.condition === undefined || rule.condition === null) return true;
  try {
    return evaluator.isTruthy(rule.condition, context);
  } catch (error) {
    if (error instanceof JsonLogicError) return valueOnError;
    throw error;
  }
}

function isRequired(evaluator: JsonLogicEvaluator, field: EngineField, context: EvaluationContext): boolean {
  if (field.isRequired) return true;
  if (field.requiredWhen === undefined || field.requiredWhen === null) return false;
  try {
    return evaluator.isTruthy(field.requiredWhen, context);
  } catch (error) {
    if (error instanceof JsonLogicError) return true;
    throw error;
  }
}

function extOf(record: JsonRecord | null | undefined): JsonRecord {
  const ext = record?.ext;
  return typeof ext === "object" && ext !== null && !Array.isArray(ext) ? (ext as JsonRecord) : {};
}

function labelOf(fields: readonly EngineField[], key: string): string {
  return fields.find((f) => f.key === key)?.label ?? key;
}

function readOnlyFields(evaluator: JsonLogicEvaluator, rules: readonly EngineRule[], context: EvaluationContext): Set<string> {
  return new Set(ordered(rules, "ReadOnly").filter((r) => holds(evaluator, r, context, true)).map((r) => r.fieldKey ?? ""));
}

/** The first applicable rule (by priority) decides each field's options. Errors allow nothing. */
function allowedOptions(evaluator: JsonLogicEvaluator, rules: readonly EngineRule[], context: EvaluationContext): Map<string, readonly string[]> {
  const allowed = new Map<string, readonly string[]>();
  for (const rule of ordered(rules, "AllowedOptions")) {
    const key = rule.fieldKey ?? "";
    if (allowed.has(key)) continue;
    try {
      if (rule.condition === undefined || rule.condition === null || evaluator.isTruthy(rule.condition, context)) {
        allowed.set(key, rule.allowedOptions ?? []);
      }
    } catch (error) {
      if (!(error instanceof JsonLogicError)) throw error;
      allowed.set(key, []);
    }
  }
  return allowed;
}

/** Field state for a record: which fields are required, read-only, hidden, and which options are allowed. */
export function evaluateFormState(
  fields: readonly EngineField[],
  rules: readonly EngineRule[],
  record: JsonRecord,
  previous: JsonRecord | null = null,
  evaluator: JsonLogicEvaluator = defaultEvaluator,
): FormState {
  const context: EvaluationContext = { data: record, previous: previous ?? undefined };
  const required = new Set(fields.filter((f) => isRequired(evaluator, f, context)).map((f) => f.key));

  const readOnly = readOnlyFields(evaluator, rules, context);
  for (const rule of ordered(rules, "Calculated")) {
    if (holds(evaluator, rule, context, true)) readOnly.add(rule.fieldKey ?? "");
  }

  // Shown while any visibility rule holds; errors show the field (hiding is cosmetic).
  const visibleByField = new Map<string, boolean>();
  for (const rule of ordered(rules, "Visible")) {
    const key = rule.fieldKey ?? "";
    visibleByField.set(key, (visibleByField.get(key) ?? false) || holds(evaluator, rule, context, true));
  }
  const hidden = new Set([...visibleByField].filter(([, visible]) => !visible).map(([key]) => key));

  return { required, readOnly, hidden, allowedOptions: allowedOptions(evaluator, rules, context) };
}

/**
 * Runs rules over a record about to be saved, in the server's order: read-only check, defaults
 * (create only), calculated values, set-fields rules, calculated values again, then validation.
 * Each rule runs at most once; a rule that can't be evaluated fails closed with `rule_error`.
 */
export function prepareRecord(
  fields: readonly EngineField[],
  rules: readonly EngineRule[],
  input: JsonRecord,
  previous: JsonRecord | null = null,
  evaluator: JsonLogicEvaluator = defaultEvaluator,
): PreparedRecord {
  const record = structuredClone(input);
  const errors: RuleError[] = [];
  const applied: RuleApplication[] = [];
  const setBy = new Map<string, string>();

  if (record.ext !== undefined && record.ext !== null && (typeof record.ext !== "object" || Array.isArray(record.ext))) {
    return { record, errors: [{ path: "ext", code: "invalid_type", message: refusal("Extension data must be an object."), ruleKey: null }], applied };
  }
  record.ext ??= {};
  // Read through record each time: clearing a field replaces the ext object.
  const ext = (): JsonRecord => record.ext as JsonRecord;
  // Holds a reference to `record`, so later evaluations see earlier changes.
  const context: EvaluationContext = { data: record, previous: previous ?? undefined };

  const failed = (rule: EngineRule, path: string) =>
    errors.push({
      path,
      code: "rule_error",
      message: refusal(`Rule '${rule.ruleKey}' could not be evaluated, so the record can't be saved. Ask an administrator to fix the rule.`),
      ruleKey: rule.ruleKey,
    });

  const tryHolds = (rule: EngineRule, path: string): boolean => {
    if (rule.condition === undefined || rule.condition === null) return true;
    try {
      return evaluator.isTruthy(rule.condition, context);
    } catch (error) {
      if (!(error instanceof JsonLogicError)) throw error;
      failed(rule, path);
      return false;
    }
  };

  const tryEvaluate = (rule: EngineRule, expression: unknown, path: string): { ok: true; value: unknown } | { ok: false } => {
    try {
      return { ok: true, value: evaluator.evaluate(expression, context) ?? null };
    } catch (error) {
      if (!(error instanceof JsonLogicError)) throw error;
      failed(rule, path);
      return { ok: false };
    }
  };

  const set = (rule: EngineRule, path: string, value: unknown) => {
    const isExt = path.startsWith("ext.");
    const parent = isExt ? ext() : record;
    const key = isExt ? path.slice(4) : path;
    const old = parent[key] ?? null;
    if (value === null && isExt) {
      // An empty extension field is absent, matching how callers clear one.
      if (old === null) return;
      record.ext = Object.fromEntries(Object.entries(ext()).filter(([k]) => k !== key));
    } else {
      if (deepEquals(old, value)) return;
      parent[key] = structuredClone(value);
    }
    applied.push({ ruleKey: rule.ruleKey, path, previous: structuredClone(old), value: structuredClone(value) });
    setBy.set(path, rule.ruleKey);
  };

  // 1. Read-only check, against what the caller loaded (on create, what they submitted).
  const seen = previous ?? record;
  const before = previous ? extOf(previous) : null;
  for (const key of [...readOnlyFields(evaluator, rules, { data: seen })].sort()) {
    const changed = previous === null ? !isEmpty(ext()[key]) : !deepEquals(ext()[key] ?? null, before?.[key] ?? null);
    if (changed) errors.push({ path: `ext.${key}`, code: "read_only", message: t("{field} can't be changed.", { field: labelOf(fields, key) }), ruleKey: null });
  }

  // 2. Defaults, on create only.
  if (previous === null) {
    for (const rule of ordered(rules, "Default")) {
      const path = `ext.${rule.fieldKey}`;
      if (!isEmpty(ext()[rule.fieldKey ?? ""]) || !tryHolds(rule, path)) continue;
      const result = tryEvaluate(rule, rule.value, path);
      if (result.ok) set(rule, path, result.value);
    }
  }

  const calculate = () => {
    for (const rule of ordered(rules, "Calculated")) {
      const path = `ext.${rule.fieldKey}`;
      if (!tryHolds(rule, path)) continue;
      const result = tryEvaluate(rule, rule.value, path);
      if (result.ok) set(rule, path, result.value);
    }
  };

  // 3-5. Calculated, set-fields (each value sees the record before its rule), calculated again.
  calculate();
  for (const rule of ordered(rules, "SetFields")) {
    if (!tryHolds(rule, "")) continue;
    const values: [string, unknown][] = [];
    let ok = true;
    for (const [path, expression] of Object.entries(rule.assignments ?? {})) {
      const result = tryEvaluate(rule, expression, path);
      if (!result.ok) {
        ok = false;
        break;
      }
      values.push([path, result.value]);
    }
    if (ok) for (const [path, value] of values) set(rule, path, value);
  }
  calculate();

  // 6. Required, validation rules and allowed options on the final record.
  for (const field of fields) {
    if (isEmpty(ext()[field.key]) && isRequired(evaluator, field, context)) {
      errors.push({ path: `ext.${field.key}`, code: "required", message: t("{field} is required.", { field: shipped(field.label ?? field.key) }), ruleKey: null });
    }
  }
  for (const rule of ordered(rules, "Validation")) {
    const passes = rule.condition !== undefined && rule.condition !== null && holds(evaluator, rule, context, false);
    if (!passes) {
      errors.push({ path: rule.fieldKey ? `ext.${rule.fieldKey}` : "", code: "rule", message: refusal(rule.message ?? `Rule '${rule.ruleKey}' failed.`), ruleKey: rule.ruleKey });
    }
  }
  for (const [key, options] of allowedOptions(evaluator, rules, context)) {
    const value = ext()[key];
    const selected: (string | null)[] = Array.isArray(value)
      ? value.map((v) => (v === null || v === undefined ? null : String(v)))
      : typeof value !== "object" && !isEmpty(value)
        ? [String(value)]
        : [];
    if (selected.some((s) => s === null || !options.includes(s))) {
      const label = labelOf(fields, key);
      errors.push({
        path: `ext.${key}`,
        code: "option_not_allowed",
        message: options.length === 0 ? t("{field} has no allowed options right now.", { field: label }) : t("{field} must be one of: {options}.", { field: label, options: options.join(", ") }),
        ruleKey: null,
      });
    }
  }

  // Name the rule behind errors on values it produced; report each error once.
  const seenErrors = new Set<string>();
  const attributed = errors
    .map((e) => {
      const ruleKey = e.ruleKey === null ? setBy.get(e.path) : undefined;
      return ruleKey === undefined ? e : { ...e, ruleKey, message: refusal(`${e.message} (set by rule '${ruleKey}')`) };
    })
    .filter((e) => {
      const id = `${e.path}\u0000${e.code}\u0000${e.ruleKey ?? ""}`;
      if (seenErrors.has(id)) return false;
      seenErrors.add(id);
      return true;
    });

  return { record, errors: attributed, applied };
}
