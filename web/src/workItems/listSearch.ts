/** Columns the server can sort the work item list by (WorkItemSort.Fields). */
export const sortableFields = ["number", "title", "typeKey", "priority", "updatedAt"] as const;
export type SortField = (typeof sortableFields)[number];

/** What the work item list shows, kept in the page's address so Back, reload and shared links bring it back. */
export interface ListSearch {
  /** JSON Logic text; everything when absent. */
  filter?: string;
  q?: string;
  /** The saved view it started from. */
  view?: string;
  /** A field, with `-` in front for descending; newest first when absent. */
  sort?: string;
}

const isSort = (value: unknown): value is string => typeof value === "string" && sortableFields.some((f) => value === f || value === `-${f}`);

/** Reads the address, leaving out what isn't usable. The router parses values that look like JSON, hence the conversions. */
export function readListSearch(search: Record<string, unknown>): ListSearch {
  const { filter, q, view, sort } = search;
  const filterText = typeof filter === "string" ? filter : typeof filter === "object" && filter !== null ? JSON.stringify(filter) : undefined;
  return {
    ...(filterText ? { filter: filterText } : {}),
    ...((typeof q === "string" && q !== "") || typeof q === "number" ? { q: String(q) } : {}),
    ...(typeof view === "string" && view !== "" ? { view } : {}),
    ...(isSort(sort) ? { sort } : {}),
  };
}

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
