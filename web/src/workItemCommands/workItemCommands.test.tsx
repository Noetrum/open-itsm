import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { ApiError } from "@/api/client";
import { describePatch, parsePatch } from "@/workItemCommands/workItemCommandModel";
import { WorkItemCommands } from "@/workItems/WorkItemCommands";
import { CommandsPage } from "@/routes/CommandsPage";

const state = vi.hoisted(() => ({
  update: vi.fn(),
  addNote: vi.fn(),
  save: vi.fn(),
  updateError: null as unknown,
  noteError: null as unknown,
  actions: [] as unknown[],
}));

vi.mock("@/api/queries", () => ({
  useWorkItemCommandsForType: () => ({ data: state.actions }),
  useUpdateWorkItem: () => ({
    mutateAsync: async (args: unknown) => {
      state.update(args);
      if (state.updateError) throw state.updateError;
    },
  }),
  useAddNote: () => ({
    mutateAsync: async (args: unknown) => {
      state.addNote(args);
      if (state.noteError) throw state.noteError;
    },
  }),
  useWorkItemCommands: () => ({ isPending: false, isError: false, data: state.actions }),
  useWorkItemCommand: () => ({ isPending: true }),
  useSaveWorkItemCommand: () => ({ mutate: state.save, isPending: false, isError: false, error: null }),
  useDeleteWorkItemCommand: () => ({ mutate: vi.fn(), isPending: false, isError: false }),
  useTypes: () => ({ data: [{ key: "incident", name: "Incident", family: "WorkItem" }, { key: "server", name: "Server", family: "ConfigurationItem" }] }),
}));

const escalate = {
  id: "a1",
  key: "escalate",
  typeKey: "incident",
  name: "Escalate",
  patch: { priority: 1, assignmentGroupId: "g1" },
  order: 0,
  isActive: true,
  updatedAt: "",
  noteTemplate: null,
  noteVisibility: "Internal",
};
const pendingVendor = { ...escalate, id: "a2", key: "pending_vendor", name: "Pending vendor", patch: { status: "pending" }, noteTemplate: "Waiting on the vendor." };
const chased = { ...escalate, id: "a3", key: "chased", name: "Chased", patch: {}, noteTemplate: "Chased the requester.", noteVisibility: "Public" };

describe("command model", () => {
  it("accepts JSON objects of editable fields only", () => {
    expect(parsePatch('{"priority": 1}')).toEqual({ patch: { priority: 1 } });
    expect(parsePatch("{")).toHaveProperty("error");
    expect(parsePatch("[1]")).toHaveProperty("error");
    expect(parsePatch("{}")).toHaveProperty("error");
    expect(parsePatch("{}", { hasNote: true })).toEqual({ patch: {} });
    expect(parsePatch("", { hasNote: true })).toEqual({ patch: {} });
    expect(parsePatch('{"title": "x"}')).toEqual({ error: "A command can't set title." });
    // Indentation doesn't count against the limit.
    expect(parsePatch(JSON.stringify({ ext: { notes: "x".repeat(4000) } }, null, 8))).toHaveProperty("patch");
    expect(parsePatch(JSON.stringify({ ext: { notes: "x".repeat(4100) } }))).toHaveProperty("error");
    expect(describePatch({ priority: 1, ext: { tier: "gold" } })).toBe('priority 1, ext {"tier":"gold"}');
  });
});

describe("WorkItemCommands", () => {
  beforeEach(() => {
    state.update.mockClear();
    state.addNote.mockClear();
    state.updateError = null;
    state.noteError = null;
    state.actions = [escalate];
  });

  it("applies an action's patch with the item's ETag", async () => {
    render(<WorkItemCommands workItemId="w1" typeKey="incident" etag='"7"' />);
    await userEvent.click(screen.getByRole("button", { name: "Escalate" }));
    expect(state.update).toHaveBeenCalledWith({ etag: '"7"', patch: escalate.patch });
    expect(state.addNote).not.toHaveBeenCalled();
  });

  it("offers an action's note for editing, then applies the patch and posts the note", async () => {
    state.actions = [pendingVendor];
    const user = userEvent.setup();
    render(<WorkItemCommands workItemId="w1" typeKey="incident" etag='"7"' />);
    await user.click(screen.getByRole("button", { name: "Pending vendor" }));
    expect(state.update).not.toHaveBeenCalled();
    const note = screen.getByLabelText(/Internal note/);
    expect(note).toHaveValue("Waiting on the vendor.");
    await user.type(note, " Ticket 42.");
    await user.click(screen.getByRole("button", { name: "Apply “Pending vendor”" }));
    expect(state.update).toHaveBeenCalledWith({ etag: '"7"', patch: { status: "pending" } });
    expect(state.addNote).toHaveBeenCalledWith({ body: "Waiting on the vendor. Ticket 42.", visibility: "Internal" });
    expect(screen.queryByRole("form")).not.toBeInTheDocument();
  });

  it("applies without a note when it's cleared, and posts note-only actions without an edit", async () => {
    state.actions = [pendingVendor, chased];
    const user = userEvent.setup();
    render(<WorkItemCommands workItemId="w1" typeKey="incident" etag='"7"' />);
    await user.click(screen.getByRole("button", { name: "Pending vendor" }));
    await user.clear(screen.getByLabelText(/Internal note/));
    await user.click(screen.getByRole("button", { name: "Apply “Pending vendor”" }));
    expect(state.update).toHaveBeenCalledTimes(1);
    expect(state.addNote).not.toHaveBeenCalled();

    await user.click(screen.getByRole("button", { name: "Chased" }));
    expect(screen.getByLabelText(/Public note/)).toHaveValue("Chased the requester.");
    await user.click(screen.getByRole("button", { name: "Apply “Chased”" }));
    expect(state.update).toHaveBeenCalledTimes(1);
    expect(state.addNote).toHaveBeenCalledWith({ body: "Chased the requester.", visibility: "Public" });
  });

  it("says when the edit was saved but the note wasn't", async () => {
    state.actions = [pendingVendor];
    state.noteError = new ApiError(403, { title: "Forbidden", detail: "Internal notes need workitems.read_internal on this work item." });
    const user = userEvent.setup();
    render(<WorkItemCommands workItemId="w1" typeKey="incident" etag='"7"' />);
    await user.click(screen.getByRole("button", { name: "Pending vendor" }));
    await user.click(screen.getByRole("button", { name: "Apply “Pending vendor”" }));
    expect(screen.getByRole("alert")).toHaveTextContent("“Pending vendor” was applied, but its note wasn't added.");
    expect(screen.queryByRole("form")).not.toBeInTheDocument();
  });

  it("shows nothing without actions, and why one wasn't applied", async () => {
    state.actions = [];
    const { unmount } = render(<WorkItemCommands workItemId="w1" typeKey="incident" etag='"7"' />);
    expect(screen.queryByRole("group")).not.toBeInTheDocument();
    unmount();

    state.actions = [escalate];
    state.updateError = new ApiError(412, { title: "Precondition failed" });
    render(<WorkItemCommands workItemId="w1" typeKey="incident" etag='"7"' />);
    await userEvent.click(screen.getByRole("button", { name: "Escalate" }));
    expect(screen.getByRole("alert")).toHaveTextContent("Someone else changed this item");
  });
});

describe("CommandsPage", () => {
  beforeEach(() => {
    state.save.mockClear();
    state.actions = [escalate];
  });

  it("doesn't let another action be opened while one is being edited", async () => {
    const user = userEvent.setup();
    render(<CommandsPage />);
    await user.click(screen.getByRole("button", { name: "Edit Escalate" }));
    expect(screen.getByRole("button", { name: "Edit Escalate" })).toBeDisabled();
  });

  it("lists actions and creates one from a checked patch", async () => {
    const user = userEvent.setup();
    render(<CommandsPage />);
    expect(screen.getByRole("row", { name: /Escalate/ })).toHaveTextContent("priority 1, assignmentGroupId g1");

    await user.click(screen.getByRole("button", { name: "New command" }));
    const form = screen.getByRole("form", { name: "New command" });
    expect(screen.getByLabelText("Type")).not.toHaveTextContent("Server");
    await user.type(screen.getByLabelText("Key"), "pending_vendor");
    await user.type(screen.getByLabelText("Name"), "Pending vendor");
    const patch = screen.getByLabelText(/Fields to set/);
    await user.clear(patch);
    await user.type(patch, '{{"title": "x"}');
    await user.click(screen.getByRole("button", { name: "Save" }));
    expect(screen.getByRole("alert")).toHaveTextContent("can't set title");
    expect(state.save).not.toHaveBeenCalled();

    await user.clear(patch);
    await user.type(patch, '{{"status": "pending"}');
    await user.click(screen.getByRole("button", { name: "Save" }));
    expect(form).toBeInTheDocument();
    expect(state.save).toHaveBeenCalledWith(
      {
        request: { key: "pending_vendor", name: "Pending vendor", typeKey: "incident", patch: { status: "pending" }, order: 0, isActive: true, noteTemplate: null, noteVisibility: "Internal" },
        existing: undefined,
      },
      expect.anything(),
    );
  });

  it("saves a note-only action with its visibility", async () => {
    const user = userEvent.setup();
    render(<CommandsPage />);
    await user.click(screen.getByRole("button", { name: "New command" }));
    await user.type(screen.getByLabelText("Key"), "chased");
    await user.type(screen.getByLabelText("Name"), "Chased");
    await user.clear(screen.getByLabelText(/Fields to set/));
    await user.type(screen.getByLabelText(/Note \(optional\)/), "Chased the requester.");
    await user.selectOptions(screen.getByLabelText("Note visibility"), "Public");
    await user.click(screen.getByRole("button", { name: "Save" }));
    expect(state.save).toHaveBeenCalledWith(
      expect.objectContaining({ request: expect.objectContaining({ patch: {}, noteTemplate: "Chased the requester.", noteVisibility: "Public" }) }),
      expect.anything(),
    );
  });
});
