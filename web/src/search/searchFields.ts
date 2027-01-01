import type { ResolvedType, Schemas } from "@/api/client";
import { stateCategories, stateName } from "@/routes/filters";
import { ciFields, editableFields, type WorkItemField } from "@/workItems/fieldCatalog";
import { shipped, t } from "@/i18n/i18n";

type TypeSummary = Schemas["TypeSummaryDto"];

/** Which list a search is of. */
export type SearchFamily = "WorkItem" | "ConfigurationItem";

/** A field a list can be searched by, with the heading it's offered under. */
export interface SearchField extends WorkItemField {
  section: string;
}

const common = t("All work items");
const field = (path: string, label: string, kind: WorkItemField["kind"], clearable = false, choices: WorkItemField["choices"] = [], section = common): SearchField => ({ path, label, kind, choices, clearable, section });

const commonCi = t("All configuration items");
const ciField = (path: string, label: string, kind: WorkItemField["kind"], clearable = false) => field(path, label, kind, clearable, [], commonCi);

/** Every field of a configuration item type, or only what they all share when no type is chosen. */
export function ciSearchFields(type: Pick<ResolvedType, "fields"> | undefined): SearchField[] {
  const custom = type === undefined ? [] : editableFields({ family: "ConfigurationItem", lifecycle: null, coreFields: [], fields: type.fields }, { includeRetired: true });
  return [
    ciField("name", t("Name"), "text"),
    ciField("description", t("Description"), "longText", true),
    ...ciFields.map((f) => ({ ...f, section: commonCi })),
    ciField("createdAt", t("Created"), "dateTime"),
    ciField("updatedAt", t("Updated"), "dateTime"),
    ciField("externalSource", t("First synced by (client id)"), "text", true),
    ciField("externalId", t("External id"), "text", true),
    ciField("lastSeenAt", t("Last synced"), "dateTime", true),
    ciField("missingSince", t("Missing since"), "dateTime", true),
    ...custom.filter((f) => f.path.startsWith("ext.")).map((f) => ({ ...f, section: t("Type fields") })),
  ];
}

/** Every field of a work item type, or only what all work items share when no type is chosen. */
export function searchFields(type: Pick<ResolvedType, "name" | "lifecycle" | "coreFields" | "fields"> | undefined): SearchField[] {
  const own = editableFields(type ?? { lifecycle: null, coreFields: [], fields: [] }, { includeRetired: true });
  const shared = own.filter((f) => ["priority", "assignmentGroupId", "assigneeId"].includes(f.path)).map((f) => ({ ...f, section: common }));
  return [
    field("title", t("Title"), "text"),
    field("description", t("Description"), "longText", true),
    field("number", t("Number (digits only)"), "wholeNumber"),
    field("stateCategory", t("State"), "choice", false, stateCategories.map((c) => ({ key: c, label: stateName(c) }))),
    ...shared,
    field("requesterId", t("Requester"), "person"),
    field("createdById", t("Created by"), "person"),
    field("createdAt", t("Created"), "dateTime"),
    field("updatedAt", t("Updated"), "dateTime"),
    field("resolvedAt", t("Resolved"), "dateTime", true),
    field("closedAt", t("Closed"), "dateTime", true),
    ...(type === undefined
      ? []
      : own.filter((f) => !shared.some((s) => s.path === f.path)).map((f) => ({ ...f, section: f.path.startsWith("ext.") ? t("Custom fields") : shipped(type.name) }))),
  ];
}

/**
 * What automation schedules can filter on (WorkItemFilter.OperationalFields). They run without anyone's access to
 * tickets, so fields holding what a ticket says or who raised it are left out.
 */
const scheduleFields = new Set([
  "status", "stateCategory", "priority", "assigneeId", "assignmentGroupId", "createdAt", "updatedAt", "resolvedAt", "closedAt", "category", "subcategory", "channel",
  "severity", "impact", "urgency", "majorIncident", "dueAt", "changeType", "risk", "plannedStartAt", "plannedEndAt",
]);
export const scheduleAllows = (path: string) => scheduleFields.has(path);

/** A type's own key and those of every type derived from it. */
export function withDerived(types: readonly TypeSummary[], key: string): string[] {
  const keys = [key];
  // Appending while iterating walks the whole tree; `includes` ends a loop that bad data could cause.
  for (const parent of keys) keys.push(...types.filter((t) => t.parentKey === parent && !keys.includes(t.key)).map((t) => t.key));
  return keys;
}
