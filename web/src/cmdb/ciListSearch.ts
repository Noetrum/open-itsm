import type { CiStatus } from "@/api/queries";
import type { Schemas } from "@/api/client";
import { condition, group, toFilter } from "@/search/filterModel";

export const ciStatuses: readonly CiStatus[] = ["Active", "Inactive", "Retired"];

/** Days without a sync after which an item counts as stale, offered as list filters. */
export const staleOptions = [7, 30, 90] as const;

/** What the configuration item list shows, kept in the page's address so Back, reload and shared links bring it back. */
export interface CiListSearch {
  q?: string;
  type?: string;
  status?: CiStatus;
  /** Only synced items not seen for this many days. */
  notSeen?: number;
  /** Only items with a date that ends soon, as reminders link to. */
  expiring?: true;
  /** JSON Logic text from advanced search. */
  filter?: string;
}

/** Reads the address, leaving out what isn't usable. The router parses values that look like JSON, hence the conversions. */
export function readCiListSearch(search: Record<string, unknown>): CiListSearch {
  const { q, type, status, notSeen, expiring, filter } = search;
  const filterText = typeof filter === "string" ? filter : typeof filter === "object" && filter !== null ? JSON.stringify(filter) : undefined;
  const knownStatus = ciStatuses.find((s) => s === status);
  const days = staleOptions.find((d) => d === notSeen);
  return {
    ...((typeof q === "string" && q !== "") || typeof q === "number" ? { q: String(q) } : {}),
    ...(typeof type === "string" && type !== "" ? { type } : {}),
    ...(knownStatus ? { status: knownStatus } : {}),
    ...(days ? { notSeen: days } : {}),
    ...(expiring === true ? { expiring } : {}),
    ...(filterText ? { filter: filterText } : {}),
  };
}

/** The simple filters as advanced search shows them, so opening it carries on from what the list shows. */
export function toAdvanced({ type, status, notSeen }: CiListSearch, types: readonly Schemas["TypeSummaryDto"][]): string {
  const conditions = [
    ...(status ? [condition("status", "==", status)] : []),
    ...(notSeen ? [condition("lastSeenAt", "older", { amount: notSeen, unit: "days" })] : []),
  ];
  return JSON.stringify(toFilter({ typeKey: type ?? "", root: group("and", conditions) }, types));
}
