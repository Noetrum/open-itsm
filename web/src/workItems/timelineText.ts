import { locale, t } from "@/i18n/i18n";


const coreLabels: Record<string, string> = {
  title: t("Title"),
  name: t("Name"),
  description: t("Description"),
  status: t("Status"),
  priority: t("Priority"),
  typeKey: t("Type"),
  requesterId: t("Requester"),
  createdById: t("Created by"),
  assigneeId: t("Assignee"),
  assignmentGroupId: t("Assignment group"),
  ownerGroupId: t("Support group"),
  externalSource: t("Synced by"),
  externalId: t("ID in its source"),
  createdAt: t("Created"),
  resolvedAt: t("Resolved"),
  closedAt: t("Closed"),
  stateCategory: t("State"),
  coreTypeKey: t("Kind"),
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

const dateFormat = new Intl.DateTimeFormat(locale(), { dateStyle: "medium", timeStyle: "short" });
const timestamp = /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2}(\.\d+)?)?(Z|[+-]\d{2}:\d{2})$/;

export const isEmptyValue = (value: unknown) => value === null || value === undefined || value === "" || (Array.isArray(value) && value.length === 0);

/** Display text for a changed value: names the server resolved, else the value itself. */
export function displayValue(value: unknown, display: string | null): string {
  if (display !== null) return display;
  if (isEmptyValue(value)) return "—";
  if (typeof value === "string") return timestamp.test(value) ? dateFormat.format(new Date(value)) : value;
  if (typeof value === "boolean") return value ? t("Yes") : t("No");
  if (Array.isArray(value) && value.every((v) => typeof v === "string")) return value.join(", ");
  return JSON.stringify(value);
}
