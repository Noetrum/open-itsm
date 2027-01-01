import { t } from "@/i18n/i18n";

/** Columns the server can sort the work item list by (WorkItemSort.Fields). */
export const sortableFields = ["number", "title", "typeKey", "priority", "updatedAt"] as const;
export type SortField = (typeof sortableFields)[number];

/** What the list can be grouped by (WorkItemService.GroupFields). */
export const groupOptions = [
  { key: "status", label: t("Status") },
  { key: "stateCategory", label: t("State") },
  { key: "priority", label: t("Priority") },
  { key: "typeKey", label: t("Type") },
  { key: "assignmentGroupId", label: t("Group") },
  { key: "assigneeId", label: t("Assignee") },
] as const;
export type GroupField = (typeof groupOptions)[number]["key"];

/** What the work item list shows, kept in the page's address so Back, reload and shared links bring it back. */
export interface ListSearch {
  /** JSON Logic text; everything when absent. */
  filter?: string;
  q?: string;
  /** The saved view it started from. */
  view?: string;
  /** A field, with `-` in front for descending; newest first when absent. */
  sort?: string;
  /** Splits the list by this field. */
  group?: GroupField;
  /** Field paths separated by commas; the person's own columns when absent. */
  columns?: string;
}

const isSort = (value: unknown): value is string => typeof value === "string" && sortableFields.some((f) => value === f || value === `-${f}`);

const isGroup = (value: unknown): value is GroupField => groupOptions.some((o) => o.key === value);

/** Reads the address, leaving out what isn't usable. The router parses values that look like JSON, hence the conversions. */
export function readListSearch(search: Record<string, unknown>): ListSearch {
  const { filter, q, view, sort, group, columns } = search;
  const filterText = typeof filter === "string" ? filter : typeof filter === "object" && filter !== null ? JSON.stringify(filter) : undefined;
  return {
    ...(filterText ? { filter: filterText } : {}),
    ...((typeof q === "string" && q !== "") || typeof q === "number" ? { q: String(q) } : {}),
    ...(typeof view === "string" && view !== "" ? { view } : {}),
    ...(isSort(sort) ? { sort } : {}),
    ...(isGroup(group) ? { group } : {}),
    ...(typeof columns === "string" && /^[\w.-]+(,[\w.-]+)*$/.test(columns) ? { columns } : {}),
  };
}

/** The items matching both filters, each JSON Logic text. */
export const combineFilters = (filter: string | undefined, other: string): string => (filter === undefined ? other : `{"and":[${filter},${other}]}`);

/** The sort after choosing a column: the way people usually want it first, then the other way round. */
export function nextSort(current: string | undefined, field: SortField): string {
  const first = field === "updatedAt" || field === "number" ? `-${field}` : field;
  const second = first === field ? `-${field}` : field;
  return current === first ? second : first;
}

let last: ListSearch = {};

/** Remembers the list as last shown, for a work item's "Work items" link. */
export const rememberListSearch = (search: ListSearch) => {
  last = search;
};
export const lastListSearch = (): ListSearch => last;

/** The groups left open on a grouped list, so coming back from a work item finds them open. */
export interface OpenGroups {
  on: string;
  values: ReadonlySet<string>;
}
let openGroups: OpenGroups = { on: "", values: new Set() };
export const rememberOpenGroups = (open: OpenGroups) => {
  openGroups = open;
};
export const lastOpenGroups = (): OpenGroups => openGroups;
