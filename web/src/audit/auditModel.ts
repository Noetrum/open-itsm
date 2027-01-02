import type { AuditEntry, AuditFilter } from "@/api/queries";
import { t } from "@/i18n/i18n";

/** Audited entity types, offered as suggestions; the filter accepts any. */
export const entityTypes = [
  "servicedesk.work_item",
  "servicedesk.note",
  "servicedesk.attachment",
  "servicedesk.watcher",
  "servicedesk.survey_answer",
  "servicedesk.time_entry",
  "servicedesk.recurring_ticket",
  "servicedesk.saved_report",
  "servicedesk.dashboard",
  "servicedesk.chat",
  "servicedesk.chat_team",
  "servicedesk.release",
  "servicedesk.release_change",
  "servicedesk.team_assignment",
  "servicedesk.assignment_pause",
  "servicedesk.work_item_relation",
  "servicedesk.approval",
  "servicedesk.approval_decision",
  "servicedesk.approval_policy",
  "servicedesk.catalog_item",
  "servicedesk.command",
  "servicedesk.external_ref",
  "servicedesk.escalation",
  "servicedesk.escalation_destination",
  "cmdb.item",
  "cmdb.command",
  "cmdb.relationship",
  "cmdb.work_item_link",
  "cmdb.identification",
  "cmdb.item_source",
  "cmdb.source_precedence",
  "cmdb.licence",
  "cmdb.supplier",
  "cmdb.agreement",
  "cmdb.agreement_item",
  "cmdb.licence_product",
  "kb.article",
  "kb.article_revision",
  "people.person",
  "people.group",
  "people.membership",
  "people.list_columns",
  "access.role",
  "access.role_assignment",
  "integrations.client",
  "integrations.api_key",
  "integrations.allowed_network",
  "integrations.allowed_origin",
  "integrations.webhook",
  "automation.rule",
  "sla.policy",
  "sla.calendar",
  "metadata.type",
  "metadata.field",
  "metadata.rule",
  "metadata.value_list",
  "metadata.value_list_item",
  "metadata.lifecycle",
  "notifications.preference",
  "notifications.announcement",
  "settings.setting",
] as const;

export type AuditForm = { entityType: string; entityId: string; actorId: string; from: string; to: string };

export const emptyForm: AuditForm = { entityType: "", entityId: "", actorId: "", from: "", to: "" };

/** Turns the form (local date-times from datetime-local inputs) into an API filter, or explains what's wrong. */
export function toFilter(form: AuditForm): { filter: AuditFilter } | { error: string } {
  const filter: AuditFilter = {};
  const entityType = form.entityType.trim();
  const entityId = form.entityId.trim();
  const actorId = form.actorId.trim();
  if (entityType) filter.entityType = entityType;
  if (entityId) {
    if (!entityType) return { error: t("Choose an entity type to filter by entity id.") };
    filter.entityId = entityId;
  }
  if (actorId) filter.actorId = actorId;
  for (const key of ["from", "to"] as const) {
    if (!form[key]) continue;
    const time = new Date(form[key]);
    if (Number.isNaN(time.getTime())) return { error: key === "from" ? t("The from time isn't valid.") : t("The to time isn't valid.") };
    filter[key] = time.toISOString();
  }
  if (filter.from && filter.to && filter.from >= filter.to) return { error: t("The end must be later than the start.") };
  return { filter };
}

const maxValueLength = 200;

/** A changed value as short text: strings as they are, anything else as JSON. */
export function formatValue(value: unknown): string {
  if (value === null || value === undefined) return t("(none)");
  const text = typeof value === "string" ? value : JSON.stringify(value);
  return text.length > maxValueLength ? `${text.slice(0, maxValueLength)}…` : text;
}

export type EntityRoute = "/work-items/$id" | "/cmdb/$id" | "/knowledge/$id";

const entityRoutes: Readonly<Record<string, EntityRoute>> = {
  "servicedesk.work_item": "/work-items/$id",
  "cmdb.item": "/cmdb/$id",
  "kb.article": "/knowledge/$id",
};

/** Where the app shows the audited record, for the types it has pages for (and not once it's deleted). */
export function entityRoute(entry: Pick<AuditEntry, "entityType" | "action">): EntityRoute | undefined {
  return entry.action === "Deleted" ? undefined : entityRoutes[entry.entityType];
}
