const coreLabels: Record<string, string> = {
  title: "Title",
  name: "Name",
  description: "Description",
  status: "Status",
  priority: "Priority",
  typeKey: "Type",
  requesterId: "Requester",
  createdById: "Created by",
  assigneeId: "Assignee",
  assignmentGroupId: "Assignment group",
  ownerGroupId: "Support group",
  externalSource: "Synced by",
  externalId: "ID in its source",
  createdAt: "Created",
  resolvedAt: "Resolved",
  closedAt: "Closed",
  stateCategory: "State",
  coreTypeKey: "Kind",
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

const dateFormat = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "short" });
const timestamp = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2}(\.\d+)?)?(Z|[+-]\d{2}:\d{2})$/;

export const isEmptyValue = (value: unknown) => value === null || value === undefined || value === "" || (Array.isArray(value) && value.length === 0);

/** Display text for a changed value: names the server resolved, else the value itself. */
export function displayValue(value: unknown, display: string | null): string {
  if (display !== null) return display;
  if (isEmptyValue(value)) return "—";
  if (typeof value === "string") return timestamp.test(value) ? dateFormat.format(new Date(value)) : value;
  if (typeof value === "boolean") return value ? "Yes" : "No";
  if (Array.isArray(value) && value.every((v) => typeof v === "string")) return value.join(", ");
  return JSON.stringify(value);
}
