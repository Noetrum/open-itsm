import type { NotificationKind } from "@/api/queries";

export const kindLabels: Record<NotificationKind, string> = {
  Received: "My request was received",
  AssignedToYou: "Something was assigned to me",
  AssignedToGroup: "Something is waiting in my group's queue",
  Replied: "Someone replied on my request",
  NoteAdded: "Someone added a note to an item assigned to me",
  FileAdded: "Someone added files to my request, or to an item assigned to me",
  Watching: "Something happened on a ticket I watch",
  Resolved: "My request was resolved",
  SlaWarning: "An item assigned to me (or my group) is close to its SLA target",
  SlaBreached: "An item assigned to me (or my group) missed its SLA target",
  Automation: "An automation rule sent me a message",
  ItemsExpiring: "A certificate, warranty or support contract I look after ends soon",
  ApprovalRequested: "A change needs my approval",
  ApprovalReminder: "A change is still waiting for my approval",
  ApprovalCompleted: "A change approval I requested, or on a change assigned to me, finished",
};
