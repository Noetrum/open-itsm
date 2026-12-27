import type { ResolvedType, Schemas } from "@/api/client";
import { stateCategories } from "@/routes/filters";
import { editableFields, type WorkItemField } from "@/workItems/fieldCatalog";

type TypeSummary = Schemas["TypeSummaryDto"];

/** A field the work item list can be searched by, with the heading it's offered under. */
export interface SearchField extends WorkItemField {
  section: string;
}

const common = "All work items";
const field = (path: string, label: string, kind: WorkItemField["kind"], clearable = false, choices: WorkItemField["choices"] = []): SearchField => ({ path, label, kind, choices, clearable, section: common });

/** Every field of a type, or only what all work items share when no type is chosen. */
export function searchFields(type: Pick<ResolvedType, "name" | "lifecycle" | "coreFields" | "fields"> | undefined): SearchField[] {
  const own = editableFields(type ?? { lifecycle: null, coreFields: [], fields: [] }, { includeRetired: true });
  const shared = own.filter((f) => ["priority", "assignmentGroupId", "assigneeId"].includes(f.path)).map((f) => ({ ...f, section: common }));
  return [
    field("title", "Title", "text"),
    field("description", "Description", "longText", true),
    field("number", "Number (digits only)", "wholeNumber"),
    field("stateCategory", "State", "choice", false, stateCategories.map((c) => ({ key: c, label: c }))),
    ...shared,
    field("requesterId", "Requester", "person"),
    field("createdById", "Created by", "person"),
    field("createdAt", "Created", "dateTime"),
    field("updatedAt", "Updated", "dateTime"),
    field("resolvedAt", "Resolved", "dateTime", true),
    field("closedAt", "Closed", "dateTime", true),
    ...(type === undefined
      ? []
      : own.filter((f) => !shared.some((s) => s.path === f.path)).map((f) => ({ ...f, section: f.path.startsWith("ext.") ? "Custom fields" : type.name }))),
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
