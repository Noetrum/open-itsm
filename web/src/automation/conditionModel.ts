import type { CoreField } from "@/workItems/itilModel";
import type { Field } from "@/forms/formRules";
import { stateCategories, stateName } from "@/routes/filters";
import { shipped, t } from "@/i18n/i18n";

/**
 * A flat condition the visual builder can edit: rows joined by AND or OR. It converts to and from
 * JSON Logic. Anything the builder can't represent (nesting, other operators) stays as JSON.
 */
export type Combinator = "and" | "or";

export type ConditionOperator = "==" | "!=" | ">" | ">=" | "<" | "<=" | "contains" | "is_empty" | "is_not_empty" | "changed";

export interface ConditionRow {
  path: string;
  operator: ConditionOperator;
  /** The value as typed; converted to a number for number fields. Unused by unary operators. */
  value: string;
}

export interface ConditionModel {
  combinator: Combinator;
  rows: ConditionRow[];
}

export type FieldKind = "text" | "number" | "choice" | "boolean" | "person" | "group";

export interface BuilderField {
  path: string;
  label: string;
  kind: FieldKind;
  choices?: readonly { key: string; label: string }[];
  /** Whether `event.changedFields` names this field (true for core fields; extension fields are reported as `ext`). */
  trackedChange: boolean;
}

export const operatorLabels: Readonly<Record<ConditionOperator, string>> = {
  "==": t("is|condition"),
  "!=": t("is not|condition"),
  ">": t("greater than|condition"),
  ">=": t("at least|condition"),
  "<": t("less than|condition"),
  "<=": t("at most|condition"),
  contains: t("contains|condition"),
  is_empty: t("is empty|condition"),
  is_not_empty: t("is not empty|condition"),
  changed: t("changed|condition"),
};

const unary: ReadonlySet<ConditionOperator> = new Set(["is_empty", "is_not_empty", "changed"]);
const comparisons: readonly ConditionOperator[] = ["==", "!=", ">", ">=", "<", "<="];

export function isUnary(operator: ConditionOperator): boolean {
  return unary.has(operator);
}

/** The operators that make sense for a field. */
export function operatorsFor(field: BuilderField | undefined): ConditionOperator[] {
  // "Is empty" would also match "No".
  if (field?.kind === "boolean") return field.trackedChange ? ["==", "!=", "changed"] : ["==", "!="];
  const base: ConditionOperator[] =
    field?.kind === "number" ? [...comparisons] : field && ["choice", "person", "group"].includes(field.kind) ? ["==", "!="] : ["==", "!=", "contains"];
  base.push("is_empty", "is_not_empty");
  if (field?.trackedChange) base.push("changed");
  return base;
}

const textTypes: ReadonlySet<Field["type"]> = new Set(["Text", "LongText", "Date", "DateTime", "Reference"]);

const extKinds: Partial<Record<Field["type"], FieldKind>> = { WholeNumber: "number", Number: "number", Choice: "choice", Boolean: "boolean", Person: "person", Group: "group" };
const coreKinds: Record<CoreField["kind"], FieldKind> = { Choice: "choice", Level: "number", Boolean: "boolean", LongText: "text", Person: "person", DateTime: "text" };

/** Choices by the names people read. */
const named = <T extends { label: string }>(choices: readonly T[]): T[] => choices.map((c) => ({ ...c, label: shipped(c.label) }));

/** Fields a work-item automation condition can test: core fields, the type's extension fields, and the event. */
export function builderFields(extFields: readonly Field[], statuses: readonly { key: string; label: string }[], coreFields: readonly CoreField[] = []): BuilderField[] {
  const fields: BuilderField[] = [
    { path: "title", label: t("Title"), kind: "text", trackedChange: true },
    { path: "description", label: t("Description"), kind: "text", trackedChange: true },
    { path: "priority", label: t("Priority"), kind: "number", trackedChange: true },
    { path: "status", label: t("Status"), kind: statuses.length > 0 ? "choice" : "text", choices: statuses, trackedChange: true },
    {
      path: "stateCategory",
      label: t("State category"),
      kind: "choice",
      choices: stateCategories.map((c) => ({ key: c, label: stateName(c) })),
      trackedChange: true,
    },
    { path: "assignmentGroupId", label: t("Assignment group"), kind: "group", trackedChange: true },
    { path: "assigneeId", label: t("Assignee"), kind: "person", trackedChange: true },
  ];
  for (const field of coreFields) {
    const choices = field.kind === "Level" ? field.levels.map((l) => ({ key: String(l.value), label: `${l.value} – ${shipped(l.label)}` })) : named(field.choices.filter((c) => c.isActive));
    fields.push({ path: field.path, label: shipped(field.label), kind: coreKinds[field.kind], choices: choices.length > 0 ? choices : undefined, trackedChange: true });
  }
  for (const field of extFields) {
    const kind = extKinds[field.type] ?? (textTypes.has(field.type) ? "text" : undefined);
    // Multi-choice fields need operators the builder doesn't offer; conditions on them stay in JSON.
    if (kind === undefined) continue;
    fields.push({ path: `ext.${field.key}`, label: shipped(field.label), kind, choices: kind === "choice" ? named(field.choices) : undefined, trackedChange: false });
  }
  fields.push(
    { path: "event.fromStatus", label: t("Event: previous status"), kind: statuses.length > 0 ? "choice" : "text", choices: statuses, trackedChange: false },
    { path: "event.toStatus", label: t("Event: new status"), kind: statuses.length > 0 ? "choice" : "text", choices: statuses, trackedChange: false },
  );
  return fields;
}

type Json = null | boolean | number | string | Json[] | { [key: string]: Json };

function typedValue(row: ConditionRow, field: BuilderField | undefined): Json {
  if (field?.kind === "number") {
    const n = Number(row.value);
    return row.value.trim() !== "" && Number.isFinite(n) ? n : row.value;
  }
  if (field?.kind === "boolean" && (row.value === "true" || row.value === "false")) return row.value === "true";
  return row.value;
}

function rowToJsonLogic(row: ConditionRow, fields: readonly BuilderField[]): Record<string, Json> {
  const field = fields.find((f) => f.path === row.path);
  const variable = { var: row.path };
  switch (row.operator) {
    case "contains":
      return { in: [row.value, variable] };
    case "is_empty":
      return { "!": variable };
    case "is_not_empty":
      return { "!!": variable };
    case "changed":
      return { in: [row.path, { var: "event.changedFields" }] };
    default:
      return { [row.operator]: [variable, typedValue(row, field)] };
  }
}

/** JSON Logic for the model, or null when it has no rows (no condition: the rule always applies). */
export function toJsonLogic(model: ConditionModel, fields: readonly BuilderField[]): Record<string, Json> | null {
  if (model.rows.length === 0) return null;
  const rows = model.rows.map((row) => rowToJsonLogic(row, fields));
  return rows.length === 1 ? rows[0] : { [model.combinator]: rows };
}

function isObject(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}

function single(value: unknown): [string, unknown] | undefined {
  if (!isObject(value)) return undefined;
  const entries = Object.entries(value);
  return entries.length === 1 ? entries[0] : undefined;
}

function varPath(value: unknown): string | undefined {
  const entry = single(value);
  return entry?.[0] === "var" && typeof entry[1] === "string" && entry[1] !== "" ? entry[1] : undefined;
}

function scalarText(value: unknown): string | undefined {
  if (typeof value === "string") return value;
  if (typeof value === "number" && Number.isFinite(value)) return String(value);
  return undefined;
}

function rowFromJsonLogic(value: unknown, fields: readonly BuilderField[]): ConditionRow | undefined {
  const isBoolean = (path: string | undefined) => fields.some((f) => f.path === path && f.kind === "boolean");
  const entry = single(value);
  if (entry === undefined) return undefined;
  const [op, args] = entry;
  if (op === "!" || op === "!!") {
    const path = varPath(Array.isArray(args) && args.length === 1 ? args[0] : args);
    return path === undefined || isBoolean(path) ? undefined : { path, operator: op === "!" ? "is_empty" : "is_not_empty", value: "" };
  }
  if (!Array.isArray(args) || args.length !== 2) return undefined;
  if (op === "in") {
    if (varPath(args[1]) === "event.changedFields" && typeof args[0] === "string" && args[0] !== "") {
      return { path: args[0], operator: "changed", value: "" };
    }
    const path = varPath(args[1]);
    return path !== undefined && typeof args[0] === "string" ? { path, operator: "contains", value: args[0] } : undefined;
  }
  if (!(comparisons as readonly string[]).includes(op)) return undefined;
  const path = varPath(args[0]);
  const text = typeof args[1] === "boolean" && isBoolean(path) ? String(args[1]) : scalarText(args[1]);
  return path === undefined || text === undefined ? undefined : { path, operator: op as ConditionOperator, value: text };
}

/** The model for a condition, or undefined when the builder can't show it faithfully (edit it as JSON instead). */
export function fromJsonLogic(condition: unknown, fields: readonly BuilderField[] = []): ConditionModel | undefined {
  if (condition === null || condition === undefined) return { combinator: "and", rows: [] };
  const entry = single(condition);
  if (entry !== undefined && (entry[0] === "and" || entry[0] === "or") && Array.isArray(entry[1])) {
    const rows = entry[1].map((rule) => rowFromJsonLogic(rule, fields));
    if (rows.length === 0 || rows.some((r) => r === undefined)) return undefined;
    return { combinator: entry[0], rows: rows as ConditionRow[] };
  }
  const row = rowFromJsonLogic(condition, fields);
  return row === undefined ? undefined : { combinator: "and", rows: [row] };
}
