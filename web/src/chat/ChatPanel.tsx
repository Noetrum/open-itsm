import { useEffect, useRef, useState, type FormEvent } from "react";
import { fieldErrors } from "@/api/problems";
import { markChatSeen, useAddNote, useChatAction, useRefreshTimeline, useWorkItemChat, type WorkItemChat } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { Textarea } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { formatDateTime } from "@/lib/dates";
import { cn } from "@/lib/utils";
import { endText } from "./chatModel";
import { ChatSoundSwitch } from "./ChatSoundSwitch";
import { useRequesterChatAlerts } from "./useChatAlerts";
import { t } from "@/i18n/i18n";

const stillHere = 30_000;

/** Tells the server what's on screen, at once for a new message and every so often to say the page is still open. */
function usePresence(workItemId: string, takesPart: boolean, last: number) {
  useEffect(() => {
    if (!takesPart) return;
    // A hidden page is still there, but nobody reads it. 0 keeps what was seen before.
    const tell = () => void markChatSeen(workItemId, document.visibilityState === "visible" ? last : 0).catch(() => undefined);
    tell();
    const timer = setInterval(tell, stillHere);
    document.addEventListener("visibilitychange", tell);
    return () => {
      clearInterval(timer);
      document.removeEventListener("visibilitychange", tell);
    };
  }, [workItemId, takesPart, last]);
}

function Messages({ messages }: { messages: WorkItemChat["messages"] }) {
  const end = useRef<HTMLDivElement>(null);
  useEffect(() => {
    const box = end.current?.parentElement;
    if (box) box.scrollTop = box.scrollHeight;
  }, [messages.length]);
  return (
    <div role="log" aria-label={t("Messages")} tabIndex={0} className="grid max-h-96 content-start gap-2 overflow-y-auto rounded-md border bg-muted/40 p-3">
      {messages.map((m) => (
        <div key={m.sequence} className={cn("max-w-[85%] rounded-lg border px-3 py-2 text-sm", m.isMine ? "justify-self-end border-primary/30 bg-accent" : "justify-self-start bg-background")}>
          <p className="mb-0.5 text-xs text-muted-foreground">
            <span className="font-medium">{m.isMine ? t("You") : m.authorName}</span> <time dateTime={m.sentAt}>{formatDateTime(m.sentAt)}</time>
          </p>
          {/* Rendered as text: messages are never interpreted as HTML or markdown. */}
          <p className="break-words whitespace-pre-wrap">{m.body}</p>
        </div>
      ))}
      <div ref={end} />
    </div>
  );
}

/** The live chat on a ticket: to start one, answer one, or talk. Shows nothing when there's none to take part in or follow. */
export function ChatPanel({ workItemId, onDraftChange }: { workItemId: string; onDraftChange?: (hasDraft: boolean) => void }) {
  const refreshTimeline = useRefreshTimeline(workItemId);
  const query = useWorkItemChat(workItemId);
  const act = useChatAction(workItemId);
  const reply = useAddNote(workItemId);
  const [writing, setWriting] = useState(false);
  const [body, setBody] = useState("");
  const [followed, setFollowed] = useState<string>();
  // One key per message, so sending it again after a lost connection can't say it twice.
  const key = useRef<{ body: string; key: string }>(undefined);

  const chat = query.data?.chat ?? null;
  const isOpen = chat !== null && chat.status !== "Ended";
  const takesPart = isOpen && (chat.isRequester || chat.isAgent);
  useRequesterChatAlerts(query.data);
  usePresence(workItemId, takesPart, query.data?.messages.at(-1)?.sequence ?? 0);

  // One that ended while it was on screen stays there; older ones are on the timeline.
  if (isOpen && followed !== chat.id) setFollowed(chat.id);
  const justEnded = chat !== null && !isOpen && followed === chat.id;
  useEffect(() => {
    if (justEnded) void refreshTimeline();
  }, [justEnded, refreshTimeline]);

  if (!query.data || (!isOpen && !justEnded && !query.data.canStart)) return null;
  const { canStart, canAnswer, messages } = query.data;

  const edit = (text: string) => {
    setBody(text);
    onDraftChange?.(text.trim() !== "");
  };
  const submit = (event?: FormEvent) => {
    event?.preventDefault();
    const text = body.trim();
    if (text === "" || act.isPending) return;
    if (key.current?.body !== text) key.current = { body: text, key: crypto.randomUUID() };
    act.mutate(
      { action: takesPart ? "send" : "start", body: text, idempotencyKey: key.current.key },
      {
        onSuccess: () => {
          key.current = undefined;
          edit("");
          setWriting(false);
        },
      },
    );
  };
  const error = fieldErrors(act.error).body ?? act.error?.message;
  const canWrite = takesPart || (writing && canStart);

  return (
    <Card className="grid gap-3">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h2 className="font-semibold">{t("Live chat")}</h2>
        {canAnswer && (
          <Button size="sm" disabled={act.isPending} onClick={() => act.mutate({ action: "accept" })}>
            {t("Answer")}
          </Button>
        )}
        {takesPart && (
          <div className="flex items-center gap-2">
            <ChatSoundSwitch />
            <Button size="sm" variant="outline" disabled={act.isPending} onClick={() => act.mutate({ action: "end" })}>
              {t("End chat")}
            </Button>
          </div>
        )}
        {!isOpen && canStart && !writing && (
          <Button size="sm" variant="outline" onClick={() => setWriting(true)}>
            {justEnded ? t("Start another chat") : t("Chat with us")}
          </Button>
        )}
      </div>
      <p role="status" className="text-sm text-muted-foreground">
        {!isOpen
          ? justEnded && !writing
            ? endText(chat)
            : t("Someone of the team is available now. What you both write is kept on the ticket, for everyone who can open it.")
          : chat.status === "Waiting"
            ? chat.isRequester
              ? t("Waiting for someone to answer. Keep this page open.")
              : t("The requester is waiting for an answer.")
            : chat.isRequester
              ? chat.agentName
                ? t("You're talking with {name}. Keep this page open.", { name: chat.agentName })
                : t("You're talking with the team. Keep this page open.")
              : chat.isAgent
                ? t("You're talking with the requester, who sees everything you write here.")
                : chat.agentName
                  ? t("{name} is talking with the requester.", { name: chat.agentName })
                  : t("Someone is talking with the requester.")}
      </p>
      {(isOpen || (justEnded && !writing)) && messages.length > 0 && <Messages messages={messages} />}
      {canWrite && (
        <form onSubmit={submit} aria-label={t("Chat")} className="grid gap-2">
          <Label htmlFor="chat-message">{t("Message")}</Label>
          <Textarea
            id="chat-message"
            rows={2}
            maxLength={4000}
            value={body}
            autoFocus={writing}
            onChange={(e) => edit(e.target.value)}
            onKeyDown={(e) => {
              // Not while an input method is composing a character: there Enter picks it.
              if (e.key === "Enter" && !e.shiftKey && !e.nativeEvent.isComposing) {
                e.preventDefault();
                submit();
              }
            }}
          />
          <div className="flex items-center gap-3">
            <Button type="submit" size="sm" disabled={act.isPending || body.trim() === ""}>
              {takesPart ? t("Send") : t("Start chat")}
            </Button>
            <span className="text-xs text-muted-foreground">{t("Enter sends, Shift+Enter starts a new line.")}</span>
          </div>
        </form>
      )}
      {justEnded && !writing && body.trim() !== "" && (
        <div className="grid gap-2 rounded-md border p-3 text-sm">
          <p>{t("This wasn't sent before the chat ended:")}</p>
          <p className="break-words whitespace-pre-wrap text-muted-foreground">{body}</p>
          <div className="flex gap-2">
            <Button size="sm" disabled={reply.isPending} onClick={() => reply.mutate({ body, visibility: "Public" }, { onSuccess: () => edit("") })}>
              {t("Add it as a reply")}
            </Button>
            <Button size="sm" variant="outline" onClick={() => edit("")}>
              {t("Discard")}
            </Button>
          </div>
        </div>
      )}
      {(error ?? reply.error) && (
        <p role="alert" className="text-sm text-destructive">
          {error ?? reply.error?.message}
        </p>
      )}
    </Card>
  );
}
