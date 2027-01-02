import type { CatalogItem, CatalogQuestion, CatalogQuestionType, SaveCatalogItem } from "@/api/catalog";
import { t } from "@/i18n/i18n";

// Matches the server: 2-63 lowercase letters, digits and underscores, starting with a letter.
const keyPattern = /^[a-z][a-z0-9_]{1,62}$/;

export const itemLimits = { name: 100, summary: 200, description: 4000, questions: 30, label: 200, help: 500, options: 100, tasks: 20, taskTitle: 150 } as const;

export const questionTypes: readonly { value: CatalogQuestionType; label: string }[] = [
  { value: "Text", label: t("Short text") },
  { value: "LongText", label: t("Long text") },
  { value: "Choice", label: t("One choice") },
  { value: "MultiChoice", label: t("Several choices") },
  { value: "YesNo", label: t("Yes or no") },
  { value: "WholeNumber", label: t("Whole number") },
  { value: "Date", label: t("Date") },
  { value: "Person", label: t("Person") },
];

/** A question as the form edits it: every type's input is kept, so switching type back and forth loses nothing. */
export interface QuestionRow {
  /** Identifies the row while editing; keys can change. */
  id: number;
  key: string;
  /** The key was typed or saved, so it no longer follows the label. */
  keyFixed: boolean;
  label: string;
  type: CatalogQuestionType;
  required: boolean;
  help: string;
  /** One option per line. */
  options: string;
  listKey: string;
  /** The row this question depends on, or null to always show it. */
  dependsOn: number | null;
  anyOf: string[];
}

/** A task as the form edits it. */
export interface TaskRow {
  id: number;
  title: string;
  description: string;
  assignmentGroupId: string;
}

export interface ItemInput {
  key: string;
  name: string;
  summary: string;
  description: string;
  category: string;
  icon: string;
  typeKey: string;
  assignmentGroupId: string;
  priority: number;
  approvalPolicyKey: string;
  requiresJustification: boolean;
  order: number;
  isActive: boolean;
  questions: readonly QuestionRow[];
  /** Done in this order for every request. */
  tasks: readonly TaskRow[];
}

export function hasOptions(type: CatalogQuestionType): boolean {
  return type === "Choice" || type === "MultiChoice";
}

export function lines(text: string): string[] {
  return text.split("\n").map((l) => l.trim()).filter(Boolean);
}

/** Answers another question can depend on; null when they come from a value list and so aren't known here. */
export function knownAnswers(row: QuestionRow): { value: string; label: string }[] | null {
  if (row.type === "YesNo") return [{ value: "true", label: t("Yes") }, { value: "false", label: t("No") }];
  return row.listKey === "" ? lines(row.options).map((o) => ({ value: o, label: o })) : null;
}

/** A key made from a label: "Which model?" becomes which_model. */
export function keyFromLabel(label: string): string {
  const key = label
    .toLowerCase()
    .normalize("NFKD")
    .replace(/[^a-z0-9]+/g, "_")
    .replace(/^[_0-9]+|_+$/g, "")
    .slice(0, 63)
    .replace(/_+$/, "");
  return key.length === 1 ? `${key}_1` : key;
}

export function newQuestion(rows: readonly QuestionRow[]): QuestionRow {
  const id = Math.max(-1, ...rows.map((r) => r.id)) + 1;
  return { id, key: "", keyFixed: false, label: "", type: "Text", required: false, help: "", options: "", listKey: "", dependsOn: null, anyOf: [] };
}

export function newTask(rows: readonly TaskRow[]): TaskRow {
  return { id: Math.max(-1, ...rows.map((r) => r.id)) + 1, title: "", description: "", assignmentGroupId: "" };
}

export function toInput(item?: CatalogItem): ItemInput {
  const questions = item?.questions ?? [];
  const position = new Map(questions.map((q, i) => [q.key, i]));
  return {
    key: item?.key ?? "",
    name: item?.name ?? "",
    summary: item?.summary ?? "",
    description: item?.description ?? "",
    category: item?.category ?? "",
    icon: item?.icon ?? "",
    typeKey: item?.typeKey ?? "service_request",
    assignmentGroupId: item?.assignmentGroup?.id ?? "",
    priority: item?.priority ?? 3,
    approvalPolicyKey: item?.approvalPolicyKey ?? "",
    requiresJustification: item?.requiresJustification ?? false,
    order: item?.order ?? 0,
    isActive: item?.isActive ?? true,
    questions: questions.map((q, id) => ({
      id,
      key: q.key,
      keyFixed: true,
      label: q.label,
      type: q.type,
      required: q.required,
      help: q.help ?? "",
      options: (q.options ?? []).join("\n"),
      listKey: q.listKey ?? "",
      dependsOn: q.showWhen ? (position.get(q.showWhen.question) ?? null) : null,
      anyOf: q.showWhen?.anyOf ?? [],
    })),
    tasks: (item?.tasks ?? []).map((t, id) => ({ id, title: t.title, description: t.description ?? "", assignmentGroupId: t.assignmentGroupId ?? "" })),
  };
}

/** Moves the row at `index` up (-1) or down (+1); out-of-range moves return the rows unchanged. */
export function moveRow<T>(rows: readonly T[], index: number, delta: -1 | 1): T[] {
  const target = index + delta;
  const next = [...rows];
  const [a, b] = [rows[index], rows[target]];
  if (a && b) [next[index], next[target]] = [b, a];
  return next;
}

/** Removes a question; ones that depended on it are always shown from then on. */
export function removeQuestion(rows: readonly QuestionRow[], id: number): QuestionRow[] {
  return rows.filter((r) => r.id !== id).map((r) => (r.dependsOn === id ? { ...r, dependsOn: null, anyOf: [] } : r));
}

export function rowKey(row: QuestionRow): string {
  return row.keyFixed ? row.key.trim() : keyFromLabel(row.label);
}

function questionError(row: QuestionRow, index: number, rows: readonly QuestionRow[]): string | null {
  const position = index + 1;
  if (row.label.trim() === "") return t("Question {position}: write the question.", { position });
  if (!keyPattern.test(rowKey(row))) return t("Question {position}: the key must be 2 to 63 lowercase letters, digits and underscores, starting with a letter.", { position });
  if (rows.findIndex((r) => rowKey(r) === rowKey(row)) !== index) return t("Question {position}: another question already has the key '{key}'.", { position, key: rowKey(row) });
  if (hasOptions(row.type) && row.listKey === "") {
    const options = lines(row.options);
    if (options.length === 0) return t("Question {position}: give at least one option, or choose a value list.", { position });
    if (options.length > itemLimits.options) return t("Question {position}: at most {max} options.", { position, max: itemLimits.options });
    if (new Set(options).size !== options.length) return t("Question {position}: each option may appear once.", { position });
  }
  if (row.dependsOn !== null) {
    const on = rows.findIndex((r) => r.id === row.dependsOn);
    const source = rows[on];
    if (!source || on >= index) return t("Question {position}: it can only depend on a question above it.", { position });
    if (source.type !== "YesNo" && !hasOptions(source.type)) return t("Question {position}: it can only depend on a yes or no or choice question.", { position });
    if (chosenAnswers(row, source).length === 0) return t("Question {position}: choose which answers to '{question}' show it.", { position, question: source.label.trim() });
  }
  return null;
}

/** The answers that show a question, without ones that are no longer options. */
function chosenAnswers(row: QuestionRow, source: QuestionRow): string[] {
  const known = knownAnswers(source);
  return known === null ? row.anyOf : row.anyOf.filter((v) => known.some((k) => k.value === v));
}

const orNull = (text: string) => (text.trim() === "" ? null : text.trim());

function toQuestion(row: QuestionRow, rows: readonly QuestionRow[]): CatalogQuestion {
  const source = row.dependsOn === null ? undefined : rows.find((r) => r.id === row.dependsOn);
  const choice = hasOptions(row.type);
  return {
    key: rowKey(row),
    label: row.label.trim(),
    type: row.type,
    required: row.required,
    help: orNull(row.help),
    options: choice && row.listKey === "" ? lines(row.options) : null,
    listKey: choice ? orNull(row.listKey) : null,
    showWhen: source ? { question: rowKey(source), anyOf: chosenAnswers(row, source) } : null,
  };
}

/** The item to save, or the first problem to fix. Mirrors the server's checks; the server has the last word. */
export function buildItem(input: ItemInput): { key: string; item: SaveCatalogItem } | { error: string } {
  if (!keyPattern.test(input.key)) return { error: t("The key must be 2 to 63 lowercase letters, digits and underscores, starting with a letter.") };
  if (input.name.trim() === "") return { error: t("Give the item a name.") };
  if (input.questions.length > itemLimits.questions) return { error: t("An item can ask at most {max} questions.", { max: itemLimits.questions }) };
  for (const [i, row] of input.questions.entries()) {
    const problem = questionError(row, i, input.questions);
    if (problem) return { error: problem };
  }
  if (input.tasks.length > itemLimits.tasks) return { error: t("An item can have at most {max} tasks.", { max: itemLimits.tasks }) };
  const untitled = input.tasks.findIndex((t) => t.title.trim() === "");
  if (untitled >= 0) return { error: t("Task {position}: say what has to be done.", { position: untitled + 1 }) };
  return {
    key: input.key,
    item: {
      name: input.name.trim(),
      summary: orNull(input.summary),
      description: orNull(input.description),
      category: orNull(input.category),
      icon: orNull(input.icon),
      typeKey: input.typeKey,
      assignmentGroupId: orNull(input.assignmentGroupId),
      priority: input.priority,
      approvalPolicyKey: orNull(input.approvalPolicyKey),
      requiresJustification: input.requiresJustification,
      questions: input.questions.map((q) => toQuestion(q, input.questions)),
      tasks: input.tasks.map((t) => ({ title: t.title.trim(), description: orNull(t.description), assignmentGroupId: orNull(t.assignmentGroupId) })),
      order: input.order,
      isActive: input.isActive,
    },
  };
}

/** `questions[2]` as people count: "Question 3". Tasks likewise. */
export function describePath(path: string): string {
  const row = /^(?:item\.)?(questions|tasks)\[(\d+)\]/.exec(path);
  if (!row) return "";
  const position = Number(row[2]) + 1;
  return `${row[1] === "tasks" ? t("Task {position}", { position }) : t("Question {position}", { position })}: `;
}
