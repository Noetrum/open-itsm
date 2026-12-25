export const stateCategories = ["New", "Active", "Pending", "Resolved", "Closed"] as const;

/** JSON Logic filter for the list endpoint; the server translates it to SQL within the caller's row-level access. */
export function stateFilter(category: string): string | undefined {
  return category === "" ? undefined : JSON.stringify({ "==": [{ var: "stateCategory" }, category] });
}
