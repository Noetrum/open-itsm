import { act, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, expect, it, vi } from "vitest";
import type { WorkItemChat } from "@/api/queries";
import { renderWithRouter } from "@/test/renderWithRouter";
import { ChatAvailability, ChatDuty } from "./ChatAvailability";
import { chatInterval, mergeChat } from "./chatModel";
import { ChatPanel } from "./ChatPanel";

const { send, reply, available, seen, state } = vi.hoisted(() => ({
  send: vi.fn<(change: object, options?: { onSuccess: () => void }) => void>(),
  reply: vi.fn(),
  available: vi.fn(),
  seen: vi.fn<(id: string, sequence: number) => Promise<void>>(() => Promise.resolve()),
  state: { chat: undefined as unknown, mine: undefined as unknown },
}));

vi.mock("@/api/queries", () => ({
  useMe: () => ({ data: { permissions: [{ permission: "workitems.chat" }] } }),
  useWorkItemChat: () => ({ data: state.chat }),
  useChatAction: () => ({ mutate: send, isPending: false, error: null }),
  useRefreshTimeline: () => vi.fn(),
  useAddNote: () => ({ mutate: reply, isPending: false, error: null }),
  useMyChats: () => ({ data: state.mine }),
  useChatAvailability: () => ({ mutate: available, isPending: false, error: null }),
  markChatSeen: seen,
}));

const message = (sequence: number, isMine = false) => ({ sequence, body: `Line ${sequence}`, authorName: "Ann", isMine, sentAt: "2027-01-01T10:00:00Z" });
const chat: NonNullable<WorkItemChat["chat"]> = { id: "c-1", status: "Active", endReason: null, agentName: "Ann", isRequester: true, isAgent: false, startedAt: "2027-01-01T10:00:00Z", endedAt: null };
const talking: WorkItemChat = { chat, canStart: false, canAnswer: false, messages: [message(1, true), message(2)] };

beforeEach(() => {
  vi.clearAllMocks();
  state.chat = talking;
});

it("keeps the messages it has and notices when some are missing", () => {
  expect(mergeChat(talking, { ...talking, messages: [message(2), message(3)] })).toMatchObject({ complete: true, merged: { messages: [{ sequence: 1 }, { sequence: 2 }, { sequence: 3 }] } });
  expect(mergeChat(talking, { ...talking, chat: { ...chat, id: "c-2" }, messages: [message(3)] }).complete).toBe(false);
});

it("asks most often while talking", () => {
  const every = (change: Partial<typeof chat>) => chatInterval({ ...talking, chat: { ...chat, ...change } });
  expect([every({}), every({ status: "Waiting" }), every({ isRequester: false }), every({ status: "Ended" }), chatInterval(undefined)]).toEqual([2000, 5000, 5000, 30_000, 30_000]);
});

it("sends with Enter, not Shift+Enter, and tries the same message again with the same key", async () => {
  await renderWithRouter(<ChatPanel workItemId="w-1" />);
  const box = await screen.findByLabelText("Message");
  await userEvent.type(box, "One{Shift>}{Enter}{/Shift}two{Enter}");
  await userEvent.click(screen.getByRole("button", { name: "Send" }));
  const [first, again] = send.mock.calls.map((c) => c[0]);
  expect(first).toMatchObject({ action: "send", body: "One\ntwo" });
  expect(again).toEqual(first);
  act(() => send.mock.calls[1]?.[1]?.onSuccess());
  expect(box).toHaveValue("");
  expect(seen).toHaveBeenCalledWith("w-1", 2);
});

it("offers what wasn't sent as a reply when the chat ends", async () => {
  const { rerender } = await renderPanel();
  await userEvent.type(await screen.findByLabelText("Message"), "One more thing");
  state.chat = { ...talking, chat: { ...chat, status: "Ended", endReason: "Finished" } };
  rerender();
  await userEvent.click(await screen.findByRole("button", { name: "Add it as a reply" }));
  expect(reply.mock.calls[0]?.[0]).toEqual({ body: "One more thing", visibility: "Public" });
});

it("starts one only when someone is available, and doesn't show old ones", async () => {
  state.chat = { ...talking, chat: { ...chat, status: "Ended", endReason: "Finished" }, canStart: true };
  await renderWithRouter(<ChatPanel workItemId="w-1" />);
  await userEvent.click(await screen.findByRole("button", { name: "Chat with us" }));
  expect(screen.queryByRole("log")).not.toBeInTheDocument();
  await userEvent.type(screen.getByLabelText("Message"), "Hi");
  await userEvent.click(screen.getByRole("button", { name: "Start chat" }));
  expect(send.mock.calls[0]?.[0]).toMatchObject({ action: "start", body: "Hi" });
  expect(seen).not.toHaveBeenCalled();
});

it("lets staff answer a waiting chat", async () => {
  state.chat = { ...talking, canAnswer: true, chat: { ...chat, status: "Waiting", agentName: null, isRequester: false } };
  await renderWithRouter(<ChatPanel workItemId="w-1" />);
  await userEvent.click(await screen.findByRole("button", { name: "Answer" }));
  expect(send).toHaveBeenCalledWith({ action: "accept" });
  expect(screen.queryByLabelText("Message")).not.toBeInTheDocument();
});

it("keeps people available and in their chats while the app is open", async () => {
  state.mine = { isEnabled: true, availableUntil: "2027-01-01T10:03:00Z", items: [{ workItemId: "w-1", status: "Active" }, { workItemId: "w-2", status: "Waiting" }] };
  vi.useFakeTimers({ shouldAdvanceTime: true });
  try {
    await renderWithRouter(
      <>
        <ChatAvailability />
        <ChatDuty />
      </>,
    );
    expect(await screen.findByRole("button", { name: "Available" })).toHaveAttribute("aria-pressed", "true");
    act(() => void vi.advanceTimersByTime(61_000));
    expect(available).toHaveBeenCalledWith(true);
    expect(seen.mock.calls).toEqual([["w-1", 0]]);
  } finally {
    vi.useRealTimers();
  }
});

/** Renders the panel so that a test can change the chat under it. */
async function renderPanel() {
  const { useState } = await import("react");
  let again = () => {};
  function Host() {
    const [, set] = useState(0);
    again = () => set((n) => n + 1);
    return <ChatPanel workItemId="w-1" />;
  }
  renderWithRouter(<Host />);
  return { rerender: () => act(() => again()) };
}
