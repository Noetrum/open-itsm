import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { ApiError } from "@/api/client";
import { describePatch, parsePatch } from "@/quickActions/quickActionModel";
import { QuickActions } from "@/workItems/QuickActions";
import { QuickActionsPage } from "@/routes/QuickActionsPage";

const state = vi.hoisted(() => ({
  update: vi.fn(),
  save: vi.fn(),
  updateError: null as unknown,
  actions: [] as unknown[],
}));

vi.mock("@/api/queries", () => ({
  useQuickActionsForType: () => ({ data: state.actions }),
  useUpdateWorkItem: () => ({ mutate: state.update, isPending: false, isError: state.updateError !== null, error: state.updateError }),
  useQuickActions: () => ({ isPending: false, isError: false, data: state.actions }),
  useQuickAction: () => ({ isPending: true }),
  useSaveQuickAction: () => ({ mutate: state.save, isPending: false, isError: false, error: null }),
  useDeleteQuickAction: () => ({ mutate: vi.fn(), isPending: false, isError: false }),
  useTypes: () => ({ data: [{ key: "incident", name: "Incident", family: "WorkItem" }, { key: "server", name: "Server", family: "ConfigurationItem" }] }),
}));

const escalate = { id: "a1", key: "escalate", typeKey: "incident", name: "Escalate", patch: { priority: 1, assignmentGroupId: "g1" }, order: 0, isActive: true, updatedAt: "" };

describe("quick action model", () => {
  it("accepts JSON objects of editable fields only", () => {
    expect(parsePatch('{"priority": 1}')).toEqual({ patch: { priority: 1 } });
    expect(parsePatch("{")).toHaveProperty("error");
    expect(parsePatch("[1]")).toHaveProperty("error");
    expect(parsePatch("{}")).toHaveProperty("error");
    expect(parsePatch('{"title": "x"}')).toEqual({ error: "A quick action can't set title." });
    // Indentation doesn't count against the limit.
    expect(parsePatch(JSON.stringify({ ext: { notes: "x".repeat(4000) } }, null, 8))).toHaveProperty("patch");
    expect(parsePatch(JSON.stringify({ ext: { notes: "x".repeat(4100) } }))).toHaveProperty("error");
    expect(describePatch({ priority: 1, ext: { tier: "gold" } })).toBe('priority 1, ext {"tier":"gold"}');
  });
});

describe("QuickActions", () => {
  beforeEach(() => {
    state.update.mockClear();
    state.updateError = null;
    state.actions = [escalate];
  });

  it("applies an action's patch with the item's ETag", async () => {
    render(<QuickActions workItemId="w1" typeKey="incident" etag='"7"' />);
    await userEvent.click(screen.getByRole("button", { name: "Escalate" }));
    expect(state.update).toHaveBeenCalledWith({ etag: '"7"', patch: escalate.patch });
  });

  it("shows nothing without actions, and why one wasn't applied", async () => {
    state.actions = [];
    const { unmount } = render(<QuickActions workItemId="w1" typeKey="incident" etag='"7"' />);
    expect(screen.queryByRole("group")).not.toBeInTheDocument();
    unmount();

    state.actions = [escalate];
    state.updateError = new ApiError(412, { title: "Precondition failed" });
    render(<QuickActions workItemId="w1" typeKey="incident" etag='"7"' />);
    await userEvent.click(screen.getByRole("button", { name: "Escalate" }));
    expect(screen.getByRole("alert")).toHaveTextContent("Someone else changed this item");
  });
});

describe("QuickActionsPage", () => {
  beforeEach(() => {
    state.save.mockClear();
    state.actions = [escalate];
  });

  it("doesn't let another action be opened while one is being edited", async () => {
    const user = userEvent.setup();
    render(<QuickActionsPage />);
    await user.click(screen.getByRole("button", { name: "Edit Escalate" }));
    expect(screen.getByRole("button", { name: "Edit Escalate" })).toBeDisabled();
  });

  it("lists actions and creates one from a checked patch", async () => {
    const user = userEvent.setup();
    render(<QuickActionsPage />);
    expect(screen.getByRole("row", { name: /Escalate/ })).toHaveTextContent("priority 1, assignmentGroupId g1");

    await user.click(screen.getByRole("button", { name: "New quick action" }));
    const form = screen.getByRole("form", { name: "New quick action" });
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
      { request: { key: "pending_vendor", name: "Pending vendor", typeKey: "incident", patch: { status: "pending" }, order: 0, isActive: true }, existing: undefined },
      expect.anything(),
    );
  });
});
