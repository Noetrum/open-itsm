import { useEffect } from "react";
import { markChatSeen, useChatAvailability, useMe, useMyChats } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { canAnswerChats } from "./chatModel";
import { ChatSoundSwitch } from "./ChatSoundSwitch";
import { useAgentChatAlerts } from "./useChatAlerts";
import { t } from "@/i18n/i18n";

/** Turns answering chats on and off. Nothing when chat is off or someone may not answer any. */
export function ChatAvailability() {
  const mine = useMyChats(canAnswerChats(useMe().data));
  const change = useChatAvailability();
  if (!mine.data?.isEnabled) return null;
  const available = mine.data.availableUntil !== null;
  return (
    <div className="grid gap-1 px-3 py-2 text-sm">
      <div className="flex items-center justify-between gap-3">
        <span>{t("Live chat")}</span>
        <Button size="sm" variant="outline" aria-pressed={available} disabled={change.isPending} onClick={() => change.mutate(!available)}>
          {available ? t("Available") : t("Not available")}
        </Button>
      </div>
      <div className="flex justify-end">
        <ChatSoundSwitch />
      </div>
      {change.error && (
        <p role="alert" className="text-xs text-destructive">
          {change.error.message}
        </p>
      )}
    </div>
  );
}

const renewEvery = 60_000;

/**
 * Alerts someone to chats, and keeps them available and in the chats they're answering, for as long as the app is open on any page. Both end by
 * themselves a few minutes after this stops.
 */
export function ChatDuty() {
  const mine = useMyChats(canAnswerChats(useMe().data));
  const { mutate } = useChatAvailability();
  useAgentChatAlerts(mine.data);
  const available = mine.data?.isEnabled === true && mine.data.availableUntil !== null;
  const answering = (mine.data?.items ?? [])
    .filter((c) => c.status === "Active")
    .map((c) => c.workItemId)
    .join(",");

  useEffect(() => {
    if (!available) return;
    const timer = setInterval(() => mutate(true), renewEvery);
    return () => clearInterval(timer);
  }, [available, mutate]);

  useEffect(() => {
    if (answering === "") return;
    // 0: still here, without having read anything.
    const timer = setInterval(() => answering.split(",").forEach((id) => void markChatSeen(id, 0).catch(() => undefined)), renewEvery);
    return () => clearInterval(timer);
  }, [answering]);

  return null;
}
