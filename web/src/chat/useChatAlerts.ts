import { useEffect, useRef } from "react";
import type { MyChats, WorkItemChat } from "@/api/queries";
import { setWaitingCount } from "@/a11y/documentTitle";
import { waitingChats } from "./chatModel";
import { playChatSound } from "./chatSound";

/**
 * For those who answer chats, on every page: how many wait for them in the tab's title, and a sound for a new one while
 * they're available or for a message in their own chat while they look at another tab.
 */
export function useAgentChatAlerts(mine: MyChats | undefined): void {
  const known = useRef<ReadonlySet<string>>(undefined);
  useEffect(() => {
    if (!mine) return;
    setWaitingCount("chats", waitingChats(mine));
    const before = known.current;
    const waiting = mine.items.filter((c) => c.status === "Waiting").map((c) => `waiting ${c.workItemId} ${c.waitingSince}`);
    const unseen = mine.items.filter((c) => c.status === "Active" && c.hasUnseen).map((c) => `unseen ${c.workItemId}`);
    known.current = new Set([...waiting, ...unseen]);
    // What was there when the app opened isn't news.
    if (!before) return;
    const isNew = (key: string) => !before.has(key);
    if ((mine.availableUntil !== null && waiting.some(isNew)) || (document.visibilityState === "hidden" && unseen.some(isNew))) playChatSound();
  }, [mine]);
  useEffect(() => () => setWaitingCount("chats", 0), []);
}

/** For the requester on the ticket's page: the team's messages that arrived while they looked at another tab. */
export function useRequesterChatAlerts(data: WorkItemChat | undefined): void {
  const isMine = data?.chat?.isRequester === true;
  const last = isMine ? (data.messages.filter((m) => !m.isMine).at(-1)?.sequence ?? 0) : 0;
  const messages = data?.messages;
  const chatId = data?.chat?.id;
  // The last one that was on screen, and the last one a sound was played for.
  const seen = useRef<{ chatId: string | undefined; sequence: number; heard: number }>(undefined);

  useEffect(() => {
    if (!isMine) return;
    const look = () => {
      if (!seen.current || seen.current.chatId !== chatId || document.visibilityState === "visible") seen.current = { chatId, sequence: last, heard: last };
      const { sequence } = seen.current;
      setWaitingCount("my chat", messages?.filter((m) => !m.isMine && m.sequence > sequence).length ?? 0);
      if (last <= seen.current.heard) return;
      seen.current.heard = last;
      playChatSound();
    };
    look();
    document.addEventListener("visibilitychange", look);
    return () => document.removeEventListener("visibilitychange", look);
  }, [isMine, chatId, last, messages]);
  useEffect(() => () => setWaitingCount("my chat", 0), []);
}
