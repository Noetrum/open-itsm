import type { ResolvedType } from "@/api/client";

/** A column people can choose, keyed by the path of the field it shows. */
export interface ListColumn {
  key: string;
  label: string;
  /** The heading it's offered under. */
  section: string;
}

/** The columns one list has whatever is in it. */
export interface ListColumnSet {
  builtIn: readonly ListColumn[];
  defaults: readonly string[];
  /** Links to the item, so it can be moved but not removed. */
  locked: string;
}

/** Server limit on the columns of a list (ListColumns.MaxColumns). */
export const maxColumns = 30;

const builtIn = (section: string, columns: Readonly<Record<string, string>>): ListColumn[] => Object.entries(columns).map(([key, label]) => ({ key, label, section }));

export const workItemColumns: ListColumnSet = {
  builtIn: builtIn("All work items", {
    number: "Number",
    title: "Title",
    typeKey: "Type",
    status: "Status",
    priority: "Priority",
    sla: "SLA",
    assignmentGroupId: "Group",
    assigneeId: "Assignee",
    updatedAt: "Updated",
    stateCategory: "State",
    requesterId: "Requester",
    createdById: "Created by",
    createdAt: "Created",
    resolvedAt: "Resolved",
    closedAt: "Closed",
    description: "Description",
  }),
  defaults: ["number", "title", "typeKey", "status", "priority", "sla", "assignmentGroupId", "assigneeId", "updatedAt"],
  locked: "number",
};

export const ciColumns: ListColumnSet = {
  builtIn: builtIn("All configuration items", {
    name: "Name",
    typeKey: "Type",
    status: "Status",
    updatedAt: "Updated",
    lastSeenAt: "Last synced",
    ownerGroupId: "Support group",
    description: "Description",
    createdAt: "Created",
    externalSource: "First synced by",
    externalId: "External id",
    missingSince: "Missing since",
  }),
  defaults: ["name", "typeKey", "status", "updatedAt", "lastSeenAt"],
  locked: "name",
};

/** The columns for the fields these types have, each once. */
export function fieldColumns(types: readonly Pick<ResolvedType, "coreFields" | "fields">[]): ListColumn[] {
  const columns = new Map<string, ListColumn>();
  const add = (column: ListColumn) => columns.has(column.key) || columns.set(column.key, column);
  for (const type of types) {
    for (const f of type.coreFields) add({ key: f.path, label: f.label, section: "Type fields" });
    for (const f of type.fields) add({ key: `ext.${f.key}`, label: f.label, section: "Custom fields" });
  }
  return [...columns.values()];
}

/** The columns to show: those chosen, or the default ones, always with the one that links to the item. */
export function shownColumns(set: ListColumnSet, chosen: readonly string[] | null | undefined): readonly string[] {
  if (!chosen || chosen.length === 0) return set.defaults;
  const columns = [...new Set(chosen)].slice(0, maxColumns);
  return columns.includes(set.locked) ? columns : [set.locked, ...columns];
}

export const isBuiltIn = (set: ListColumnSet, key: string) => set.builtIn.some((c) => c.key === key);

/** A column's heading. A field that no type shown has goes by its key. */
export const columnLabel = (key: string, columns: readonly ListColumn[]) => columns.find((c) => c.key === key)?.label ?? key.replace(/^ext\./, "").replaceAll("_", " ");
