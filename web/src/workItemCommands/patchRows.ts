import type { ResolvedType } from "@/api/client";
import { editableFields, textFields, type WorkItemField } from "@/workItems/fieldCatalog";
import { parseCiPatch, parsePatch, workItemCommandLimits } from "./workItemCommandModel";
import { locale, t } from "@/i18n/i18n";

/** One field a command sets. `undefined` means no value was chosen yet; `null` clears the field. */
export interface PatchRow {
  path: string;
  value: unknown;
}

const isRecord = (value: unknown): value is Record<string, unknown> => typeof value === "object" && value !== null && !Array.isArray(value);

/** A patch as rows, one per field, with extension fields as `ext.<key>`. */
export function toRows(patch: Readonly<Record<string, unknown>>): PatchRow[] {
  return Object.entries(patch).flatMap(([path, value]) =>
    path === "ext" && isRecord(value) ? Object.entries(value).map(([key, v]) => ({ path: `ext.${key}`, value: v })) : [{ path, value }],
  );
}

/** The patch the rows stand for. Rows without a value yet are left out; see {@link incompleteRow}. */
export function fromRows(rows: readonly PatchRow[]): Record<string, unknown> {
  const patch: Record<string, unknown> = {};
  const ext: Record<string, unknown> = {};
  for (const { path, value } of rows) {
    if (value === undefined) continue;
    if (path.startsWith("ext.")) ext[path.slice(4)] = value;
    else patch[path] = value;
  }
  return Object.keys(ext).length > 0 ? { ...patch, ext } : patch;
}

/** The first row still waiting for a value, which would otherwise be dropped without a word. */
export const incompleteRow = (rows: readonly PatchRow[]): PatchRow | undefined => rows.find((r) => r.value === undefined);

/** Whether the builder has an input for the value; if not, it's shown as JSON and kept as it is. */
export function canEditValue(field: WorkItemField | undefined, value: unknown): boolean {
  if (field === undefined) return false;
  if (value === undefined) return true;
  if (value === null) return field.clearable;
  switch (field.kind) {
    case "number":
    case "wholeNumber":
    case "level":
      return typeof value === "number";
    case "boolean":
      return typeof value === "boolean";
    case "multiChoice":
      return Array.isArray(value) && value.every((v) => typeof v === "string");
    default:
      return typeof value === "string";
  }
}

/** Sets one row's value, dropping the values of rows (a subcategory) that don't belong to the new parent. */
export function withRowValue(fields: readonly WorkItemField[], rows: readonly PatchRow[], path: string, value: unknown): PatchRow[] {
  return rows.map((row) => {
    if (row.path === path) return { ...row, value };
    const field = fields.find((f) => f.path === row.path);
    if (field?.parentPath !== path || typeof row.value !== "string") return row;
    return field.choices.find((c) => c.key === row.value)?.parentKey === value ? row : { ...row, value: undefined };
  });
}

/** A patch in words for lists: "Priority: P1, Assignee: cleared". Fields the type doesn't have show as they're stored. */
export function describePatch(patch: Readonly<Record<string, unknown>>, fields: readonly WorkItemField[], groupNames: ReadonlyMap<string, string>): string {
  return toRows(patch)
    .map(({ path, value }) => {
      const field = fields.find((f) => f.path === path);
      return `${field?.label ?? path}: ${describeValue(field, value, groupNames)}`;
    })
    .join(", ");
}

const listFormat = new Intl.ListFormat(locale());

function describeValue(field: WorkItemField | undefined, value: unknown, groupNames: ReadonlyMap<string, string>): string {
  if (value === null) return t("cleared");
  if (typeof value === "boolean") return value ? t("Yes") : t("No");
  if (Array.isArray(value)) return listFormat.format(value.map((v) => describeValue(field, v, groupNames)));
  if (typeof value === "object") return JSON.stringify(value);
  const text = String(value);
  if (field?.kind === "group") return groupNames.get(text) ?? t("a chosen group");
  if (field?.kind === "person") return t("a chosen person");
  return field?.choices.find((c) => c.key === text)?.label ?? text;
}

/** What a {@link PatchBuilder} builds: which fields it offers and how the result is written. */
export interface PatchDialect {
  fields: (type: ResolvedType) => WorkItemField[];
  parse: (text: string) => { patch: Record<string, unknown> } | { error: string };
  toRows: (patch: Readonly<Record<string, unknown>>) => PatchRow[];
  fromRows: (rows: readonly PatchRow[]) => Record<string, unknown>;
  jsonLabel: string;
  jsonHint: string;
  hint: string;
  emptyText: string;
}

/** A command's fields, as the JSON merge patch it applies. */
export const commandPatch: PatchDialect = {
  fields: editableFields,
  parse: (text) => parsePatch(text, { hasNote: true }),
  toRows,
  fromRows,
  jsonLabel: t("Fields to set (JSON merge patch)"),
  jsonHint:
    t("Any work item field except title and description, such as status, priority, assignmentGroupId, category or ext. Use null to clear a field. Values are checked when someone runs the command, against that item."),
  hint: t("Values are checked when someone runs the command, against that item."),
  emptyText: t("No fields yet. A command can also just offer a note."),
};

/** The same for a command on configuration items. */
export const ciCommandPatch: PatchDialect = {
  ...commandPatch,
  parse: (text) => (text.trim() === "{}" ? { patch: {} } : parseCiPatch(text)),
  jsonHint: t("status (Active, Inactive or Retired), ownerGroupId, and the type's own fields under ext. Use null to clear a field. The type's fields are checked when someone runs the command, against that item."),
  hint: t("The type's own fields are checked when someone runs the command, against that item."),
  emptyText: t("No fields yet. Add at least one."),
};

/** A bulk update's fields: everything an edit can change, on work items and configuration items alike. */
export const bulkUpdatePatch: PatchDialect = {
  ...commandPatch,
  fields: (type) => [...textFields(type), ...editableFields(type)],
  parse: (text) => parsePatch(text, { hasNote: true, withText: true, maxLength: workItemCommandLimits.bulkPatch }),
  jsonHint: t("Any field an edit can change, with the type's own fields under ext. Use null to clear a field. Values are checked against each item."),
  hint: t("Every item gets the same values. Each one is checked as if you edited it yourself."),
  emptyText: t("No fields yet. Add the ones to change."),
};
