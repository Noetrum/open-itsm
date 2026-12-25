const coreLabels: Record<string, string> = {
  title: "Title",
  description: "Description",
  status: "Status",
  priority: "Priority",
  typeKey: "Type",
  requesterId: "Requester",
  createdById: "Created by",
  assigneeId: "Assignee",
  assignmentGroupId: "Assignment group",
  createdAt: "Created",
  resolvedAt: "Resolved",
  closedAt: "Closed",
};

/** A field path's label: core fields by name, admin fields (`ext.<key>`) by their label when known. */
export function fieldLabel(path: string, extLabels: Record<string, string>): string {
  if (path in coreLabels) return coreLabels[path];
  if (path.startsWith("ext.")) {
    const key = path.slice(4);
    return extLabels[key] ?? key;
  }
  return path;
}

/** Display text for a changed value: names the server resolved, else the value itself. */
export function displayValue(value: unknown, display: string | null): string {
  if (display !== null) return display;
  if (value === null || value === undefined || value === "") return "—";
  if (typeof value === "string") return value;
  return JSON.stringify(value);
}
