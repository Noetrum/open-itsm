import type { NotificationKind } from "@/api/queries";

export const kindLabels: Record<NotificationKind, string> = {
  Received: "My request was received",
  AssignedToYou: "Something was assigned to me",
  AssignedToGroup: "Something is waiting in my group's queue",
  Replied: "Someone replied on my request",
  NoteAdded: "Someone added a note to an item assigned to me",
  Resolved: "My request was resolved",
};
