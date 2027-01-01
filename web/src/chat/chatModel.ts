import type { WorkItemChat } from "@/api/queries";
import { t } from "@/i18n/i18n";

type Me = { permissions: readonly { permission: string }[] } | undefined;

/** Only hides controls; the API enforces access. */
export const canAnswerChats = (me: Me) => me?.permissions.some((p) => p.permission === "workitems.chat") ?? false;

/** How many chats want attention: those nobody answers yet, which are always unseen, and one's own with new messages. */
export const waitingChats = (mine: { items: readonly { hasUnseen: boolean }[] }) => mine.items.filter((c) => c.hasUnseen).length;

/** How often to ask for news, in milliseconds: often while talking, now and then to notice that a chat can start. */
export function chatInterval(data: WorkItemChat | undefined): number {
  const chat = data?.chat;
  if (!chat || chat.status === "Ended") return 30_000;
  return chat.status === "Active" && (chat.isRequester || chat.isAgent) ? 2_000 : 5_000;
}

/** Adds the new messages to those already here. `complete` is false when earlier ones of a newer chat are missing. */
export function mergeChat(before: WorkItemChat | undefined, now: WorkItemChat): { merged: WorkItemChat; complete: boolean } {
  const known = before?.chat && before.chat.id === now.chat?.id ? before.messages : [];
  const last = known.at(-1)?.sequence ?? 0;
  const messages = [...known, ...now.messages.filter((m) => m.sequence > last)];
  return { merged: { ...now, messages }, complete: messages.every((m, i) => m.sequence === i + 1) };
}

export function endText(chat: NonNullable<WorkItemChat["chat"]>): string {
  if (chat.endReason === "Unanswered") return chat.isRequester ? t("Nobody could answer in time. Your messages are on the ticket, and the team will reply there.") : t("Nobody answered this chat in time.");
  if (chat.endReason === "RequesterLeft") return chat.isRequester ? t("The chat ended because this page lost its connection for a while.") : t("The requester left the chat.");
  if (chat.endReason === "TicketClosed") return t("The chat ended because the ticket was closed.");
  return t("The chat has ended. Its messages are on the timeline.");
}
