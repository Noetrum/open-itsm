import type { NotificationKind } from "@/api/queries";
import { t } from "@/i18n/i18n";

export const kindLabels: Record<NotificationKind, string> = {
  Received: t("My request was received"),
  AssignedToYou: t("Something was assigned to me"),
  AssignedToGroup: t("Something is waiting in my group's queue"),
  Replied: t("Someone replied on my request"),
  NoteAdded: t("Someone added a note to an item assigned to me"),
  FileAdded: t("Someone added files to my request, or to an item assigned to me"),
  Watching: t("Something happened on a ticket I watch"),
  Resolved: t("My request was resolved"),
  SlaWarning: t("An item assigned to me (or my group) is close to its SLA target"),
  SlaBreached: t("An item assigned to me (or my group) missed its SLA target"),
  Automation: t("An automation rule sent me a message"),
  ItemsExpiring: t("A certificate, warranty or support contract I look after ends soon"),
  ApprovalRequested: t("A change needs my approval"),
  ApprovalReminder: t("A change is still waiting for my approval"),
  ApprovalCompleted: t("A change approval I requested, or on a change assigned to me, finished"),
};
