import type { Schemas } from "@/api/client";
import type { WorkItemField, WorkItemFieldKind } from "@/workItems/fieldCatalog";
import { withDerived } from "./searchFields";
import { t } from "@/i18n/i18n";

type TypeSummary = Schemas["TypeSummaryDto"];

/** Server limit on a filter's length (JsonLogicFilter.MaxLength). */
export const filterMaxLength = 4096;

export type Combinator = "and" | "or";
export type SearchOperator =
  | "==" | "!=" | ">" | ">=" | "<" | "<="
  | "contains" | "not_contains"
  | "in" | "not_in"
  | "has_any" | "has_none"
  | "last" | "older" | "next"
  | "empty" | "not_empty";

export const timeUnits = ["minutes", "hours", "days", "weeks"] as const;
export interface Span {
  amount: number;
  unit: (typeof timeUnits)[number];
}

interface NodeBase {
  /** Identifies the node while editing; not part of the filter. */
  id: number;
}
export interface ConditionNode extends NodeBase {
  kind: "condition";
  path: string;
  operator: SearchOperator;
  /** A scalar, a list for the list operators or a {@link Span}; `undefined` until one is chosen. */
  value: unknown;
}
export interface GroupNode extends NodeBase {
  kind: "group";
  combinator: Combinator;
  children: FilterNode[];
}
/** JSON Logic the builder has no controls for. It's shown and kept as it is. */
export interface RawNode extends NodeBase {
  kind: "raw";
  json: unknown;
}
export type FilterNode = ConditionNode | GroupNode | RawNode;

/** What the builder edits: conditions on the items of one type, or of any type when `typeKey` is empty. */
export interface SearchModel {
  typeKey: string;
  root: GroupNode;
}

let lastId = 0;
export const condition = (path: string, operator: SearchOperator, value?: unknown): ConditionNode => ({ id: ++lastId, kind: "condition", path, operator, value });
export const group = (combinator: Combinator, children: FilterNode[] = []): GroupNode => ({ id: ++lastId, kind: "group", combinator, children });
const raw = (json: unknown): RawNode => ({ id: ++lastId, kind: "raw", json });

export const operatorLabels: Readonly<Record<SearchOperator, string>> = {
  "==": t("is|condition"),
  "!=": t("is not|condition"),
  ">": t("is more than|condition"),
  ">=": t("is at least|condition"),
  "<": t("is less than|condition"),
  "<=": t("is at most|condition"),
  contains: t("contains|condition"),
  not_contains: t("doesn't contain|condition"),
  in: t("is any of|condition"),
  not_in: t("is none of|condition"),
  has_any: t("includes any of|condition"),
  has_none: t("includes none of|condition"),
  last: t("is in the last|condition"),
  older: t("is longer ago than|condition"),
  next: t("is in the next|condition"),
  empty: t("is empty|condition"),
  not_empty: t("is not empty|condition"),
};
const timeLabels: Partial<Record<SearchOperator, string>> = { "<": t("is before|condition"), ">=": t("is on or after|condition") };

export const operatorLabel = (operator: SearchOperator, kind: WorkItemFieldKind) =>
  (kind === "date" || kind === "dateTime" ? timeLabels[operator] : undefined) ?? operatorLabels[operator];

const operatorsByKind: Readonly<Record<WorkItemFieldKind, readonly SearchOperator[]>> = {
  text: ["contains", "not_contains", "==", "!="],
  longText: ["contains", "not_contains"],
  number: ["==", "!=", ">", ">=", "<", "<="],
  wholeNumber: ["==", "!=", ">", ">=", "<", "<="],
  level: ["==", "!=", "in", "not_in", ">=", "<="],
  choice: ["==", "!=", "in", "not_in"],
  multiChoice: ["has_any", "has_none"],
  boolean: ["=="],
  date: ["last", "older", "next", ">=", "<"],
  dateTime: ["last", "older", "next", ">=", "<"],
  person: ["==", "!="],
  group: ["==", "!=", "in", "not_in"],
  reference: ["==", "!="],
};

export const operatorsFor = (field: WorkItemField): SearchOperator[] => [...operatorsByKind[field.kind], ...(field.clearable ? (["empty", "not_empty"] as const) : [])];

export const takesNoValue = (operator: SearchOperator) => operator === "empty" || operator === "not_empty";
export const takesList = (operator: SearchOperator) => operator === "in" || operator === "not_in" || operator === "has_any" || operator === "has_none";
export const takesSpan = (operator: SearchOperator) => operator === "last" || operator === "older" || operator === "next";

const isRecord = (value: unknown): value is Record<string, unknown> => typeof value === "object" && value !== null && !Array.isArray(value);
const isScalar = (value: unknown) => typeof value === "string" || typeof value === "number" || typeof value === "boolean";
export const isSpan = (value: unknown): value is Span =>
  isRecord(value) && typeof value.amount === "number" && Number.isInteger(value.amount) && value.amount >= 0 && timeUnits.some((u) => u === value.unit);

/** The condition with another operator, keeping its value when the new operator can use it. */
export function withOperator(node: ConditionNode, operator: SearchOperator): ConditionNode {
  const { value } = node;
  if (takesNoValue(operator)) return { ...node, operator, value: undefined };
  if (takesSpan(operator)) return { ...node, operator, value: isSpan(value) ? value : { amount: 7, unit: "days" } };
  if (takesList(operator)) return { ...node, operator, value: Array.isArray(value) ? value : isScalar(value) ? [value] : undefined };
  return { ...node, operator, value: Array.isArray(value) ? (value[0] as unknown) : isSpan(value) ? undefined : value };
}

export function hasValue({ operator, value }: ConditionNode): boolean {
  if (takesNoValue(operator)) return true;
  if (takesList(operator)) return Array.isArray(value) && value.length > 0;
  if (takesSpan(operator)) return isSpan(value);
  return isScalar(value) && value !== "" && !Number.isNaN(value);
}

/** Whether the builder's inputs can show the condition; a field of another type or an unusual value can't be. */
export function canEdit(field: WorkItemField | undefined, node: ConditionNode): field is WorkItemField {
  if (field === undefined || !operatorsFor(field).includes(node.operator)) return false;
  if (node.value === undefined || takesNoValue(node.operator) || takesSpan(node.operator)) return true;
  const expected = field.kind === "boolean" ? "boolean" : ["number", "wholeNumber", "level"].includes(field.kind) ? "number" : "string";
  return (takesList(node.operator) ? (node.value as unknown[]) : [node.value]).every((v) => typeof v === expected);
}

/** The first condition still waiting for a value, which would otherwise be left out without a word. */
export function incompleteCondition(node: FilterNode): ConditionNode | undefined {
  if (node.kind === "group") return node.children.map(incompleteCondition).find((c) => c !== undefined);
  return node.kind === "condition" && !hasValue(node) ? node : undefined;
}

/** Replaces a node anywhere in the tree, or removes it when `next` is null. */
export function replaceNode(root: GroupNode, id: number, next: FilterNode | null): GroupNode {
  return {
    ...root,
    children: root.children.flatMap((child) => {
      if (child.id === id) return next === null ? [] : [next];
      return [child.kind === "group" ? replaceNode(child, id, next) : child];
    }),
  };
}

function conditionLogic({ path, operator, value }: ConditionNode): unknown {
  const field = { var: path };
  const has = () => {
    const each = (value as unknown[]).map((v) => ({ in: [v, field] }));
    return each.length === 1 ? each[0] : { or: each };
  };
  const span = isSpan(value) ? [value.amount, value.unit] : [];
  switch (operator) {
    case "empty":
      return { "==": [field, null] };
    case "not_empty":
      return { "!=": [field, null] };
    case "contains":
      return { contains: [field, value] };
    case "not_contains":
      return { "!": { contains: [field, value] } };
    case "in":
      return { in: [field, value] };
    case "not_in":
      return { "!": { in: [field, value] } };
    case "has_any":
      return has();
    case "has_none":
      return { "!": has() };
    case "last":
      return { ">=": [field, { ago: span }] };
    case "older":
      return { "<": [field, { ago: span }] };
    case "next":
      return { "<=": [{ ago: [0, "minutes"] }, field, { fromNow: span }] };
    default:
      return { [operator]: [field, value] };
  }
}

/** JSON Logic for a node, or undefined when it holds no finished condition. */
export function toLogic(node: FilterNode): unknown {
  if (node.kind === "raw") return node.json;
  if (node.kind === "condition") return hasValue(node) ? conditionLogic(node) : undefined;
  const parts = node.children.map(toLogic).filter((part) => part !== undefined);
  return parts.length === 0 ? undefined : parts.length === 1 ? parts[0] : { [node.combinator]: parts };
}

function typeLogic(typeKey: string, types: readonly TypeSummary[]): unknown {
  const type = types.find((t) => t.key === typeKey);
  // Every core work item type stands on its own, but core configuration item types derive from each other (servers are computers).
  if (type?.isCore && type.family === "WorkItem") return { "==": [{ var: "coreTypeKey" }, typeKey] };
  const keys = withDerived(types, typeKey);
  return keys.length === 1 ? { "==": [{ var: "typeKey" }, typeKey] } : { in: [{ var: "typeKey" }, keys] };
}

/** The whole search as a filter; `true` (everything) when nothing is narrowed. */
export function toFilter({ typeKey, root }: SearchModel, types: readonly TypeSummary[]): unknown {
  const conditions = toLogic(root);
  if (typeKey === "") return conditions ?? true;
  const type = typeLogic(typeKey, types);
  if (conditions === undefined) return type;
  return { and: [type, ...(isRecord(conditions) && Array.isArray(conditions.and) ? (conditions.and as unknown[]) : [conditions])] };
}

function single(value: unknown): [string, unknown] | undefined {
  const entries = isRecord(value) ? Object.entries(value) : [];
  return entries.length === 1 ? entries[0] : undefined;
}

function varPath(value: unknown): string | undefined {
  const entry = single(value);
  return entry?.[0] === "var" && typeof entry[1] === "string" ? entry[1] : undefined;
}

function readSpan(value: unknown, name: "ago" | "fromNow"): Span | undefined {
  const entry = single(value);
  if (entry?.[0] !== name || !Array.isArray(entry[1]) || entry[1].length !== 2) return undefined;
  const span = { amount: entry[1][0] as unknown, unit: entry[1][1] as unknown };
  return isSpan(span) ? span : undefined;
}

function readCondition(rule: unknown): ConditionNode | undefined {
  const [op, args] = single(rule) ?? [];
  if (op === undefined) return undefined;
  if (op === "!") {
    const inner = readCondition(Array.isArray(args) && args.length === 1 ? args[0] : args);
    const opposite = ({ contains: "not_contains", in: "not_in", has_any: "has_none" } as const)[inner?.operator as string];
    return inner && opposite ? { ...inner, operator: opposite } : undefined;
  }
  if (!Array.isArray(args)) return undefined;
  if (op === "or") {
    // "Includes any of" is stored as one test per value.
    const each = args.map(readCondition);
    const path = each[0]?.path;
    return path !== undefined && each.length > 1 && each.every((c) => c?.operator === "has_any" && c.path === path)
      ? condition(path, "has_any", each.flatMap((c) => c?.value as unknown[]))
      : undefined;
  }
  if (op === "<=" && args.length === 3) {
    const [from, middle, to] = args as unknown[];
    const path = varPath(middle);
    const now = readSpan(from, "ago");
    const span = readSpan(to, "fromNow");
    return path !== undefined && now?.amount === 0 && span ? condition(path, "next", span) : undefined;
  }
  if (args.length !== 2) return undefined;
  const [left, right] = args as unknown[];
  if (op === "in" && varPath(right) !== undefined) return isScalar(left) ? condition(varPath(right) ?? "", "has_any", [left]) : undefined;
  const path = varPath(left);
  if (path === undefined) return undefined;
  if (op === "in") return Array.isArray(right) && right.length > 0 && right.every(isScalar) ? condition(path, "in", right) : undefined;
  if (op === "contains") return typeof right === "string" && right !== "" ? condition(path, "contains", right) : undefined;
  if (right === null) return op === "==" ? condition(path, "empty") : op === "!=" ? condition(path, "not_empty") : undefined;
  const ago = readSpan(right, "ago");
  if (ago) return op === ">=" ? condition(path, "last", ago) : op === "<" ? condition(path, "older", ago) : undefined;
  return ["==", "!=", ">", ">=", "<", "<="].includes(op) && isScalar(right) && right !== "" ? condition(path, op as SearchOperator, right) : undefined;
}

function readNode(rule: unknown): FilterNode {
  const known = readCondition(rule);
  if (known) return known;
  const [op, args] = single(rule) ?? [];
  return (op === "and" || op === "or") && Array.isArray(args) && args.length > 0 ? group(op, args.map(readNode)) : raw(rule);
}

function readType(rule: unknown, types: readonly TypeSummary[]): string | undefined {
  const found = readCondition(rule);
  if (found?.path !== "coreTypeKey" && found?.path !== "typeKey") return undefined;
  const key: unknown = Array.isArray(found.value) ? found.value[0] : found.value;
  // Only what choosing the type would write, so any other test on the type stays a condition.
  return typeof key === "string" && types.some((t) => t.key === key) && JSON.stringify(typeLogic(key, types)) === JSON.stringify(rule) ? key : undefined;
}

/** The search a filter stands for. Parts without controls are kept as JSON, so nothing is lost. */
export function fromFilter(filter: unknown, types: readonly TypeSummary[]): SearchModel {
  if (filter === true) return { typeKey: "", root: group("and") };
  const wholeType = readType(filter, types);
  if (wholeType !== undefined) return { typeKey: wholeType, root: group("and") };

  const [op, args] = single(filter) ?? [];
  const required = op === "and" && Array.isArray(args) ? (args as unknown[]) : [];
  const typeAt = required.findIndex((rule) => readType(rule, types) !== undefined);
  const typeKey = typeAt < 0 ? undefined : readType(required[typeAt], types);
  const rest = typeAt < 0 ? filter : { and: required.toSpliced(typeAt, 1) };
  const parts = single(rest);
  const only = parts?.[0] === "and" && Array.isArray(parts[1]) && parts[1].length === 1 ? (parts[1][0] as unknown) : rest;
  const node = readNode(only);
  return { typeKey: typeKey ?? "", root: node.kind === "group" ? node : group("and", [node]) };
}
