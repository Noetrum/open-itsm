import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { WorkItemPage } from "@/routes/WorkItemPage";
import { renderWithRouter } from "@/test/renderWithRouter";

const state = vi.hoisted(() => ({ shown: [] as string[], capabilities: undefined as undefined | { canUpdate: boolean; canAssign: boolean; canComment: boolean; canWriteInternal: boolean; canEscalate: boolean; canAttach: boolean } }));

const item = {
  id: "0190f000-0000-7000-8000-000000000001",
  number: "INC000001",
  typeKey: "incident",
  coreTypeKey: "incident",
  title: "Laptop won't boot",
  description: null,
  status: "new",
  statusLabel: "New",
  stateCategory: "New",
  priority: 3,
  requester: { id: "p1", displayName: "Ann" },
  createdBy: { id: "p1", displayName: "Ann" },
  assignmentGroup: null,
  assignee: null,
  createdAt: "2026-12-01T00:00:00Z",
  updatedAt: "2026-12-01T00:00:00Z",
  resolvedAt: null,
  closedAt: null,
  ext: {},
  itil: {},
};

vi.mock("@/chat/ChatPanel", () => ({ ChatPanel: () => null }));
vi.mock("@/time/WorkItemTime", () => ({ WorkItemTime: () => null }));
vi.mock("@/api/queries", () => ({
  useWorkItem: () => ({ isPending: false, isError: false, data: { item, etag: '"1"' } }),
  useWorkItemCapabilities: () => ({ data: state.capabilities }),
  useTimeline: (_id: string, show: string) => (state.shown.push(show), { isPending: false, isError: false, data: { pages: [{ items: [] }] } }),
  useWorkItemSla: () => ({ data: undefined }),
  useType: () => ({ data: { key: "incident", fields: [], rules: [], coreFields: [] } }),
  useMe: () => ({ data: { permissions: [{ permission: "workitems.update" }, { permission: "workitems.comment" }, { permission: "workitems.read_internal" }] } }),
}));

vi.mock("@/workItems/WorkItemCommands", () => ({ WorkItemCommands: () => <p>commands</p> }));
vi.mock("@/workItems/WorkItemRelations", () => ({ WorkItemRelations: ({ canEdit }: { canEdit: boolean }) => <p>relations {canEdit ? "editable" : "read-only"}</p> }));
vi.mock("@/workItems/WorkItemEscalations", () => ({ WorkItemEscalations: ({ canEscalate }: { canEscalate: boolean }) => <p>escalations {canEscalate ? "allowed" : "read-only"}</p> }));
vi.mock("@/workItems/WorkItemAttachments", () => ({ WorkItemAttachments: ({ canAttach, canAttachInternal }: { canAttach: boolean; canAttachInternal: boolean }) => <p>files {canAttach ? (canAttachInternal ? "internal" : "public") : "read-only"}</p> }));
vi.mock("@/surveys/WorkItemSurvey", () => ({ WorkItemSurvey: () => null }));
vi.mock("@/workItems/WorkItemExternalRefs", () => ({ WorkItemExternalRefs: () => null }));
vi.mock("@/workItems/WorkItemWatchers", () => ({ WorkItemWatchers: () => null }));
vi.mock("@/workItems/Timeline", () => ({ Timeline: () => null }));
vi.mock("@/workItems/AddNoteForm", () => ({ AddNoteForm: ({ canWriteInternal }: { canWriteInternal: boolean }) => <p>note form {canWriteInternal ? "internal" : "public"}</p> }));

describe("WorkItemPage", () => {
  beforeEach(() => {
    state.capabilities = undefined;
  });

  it("hides edit controls until the server says this item may be changed", async () => {
    await renderWithRouter(<WorkItemPage id={item.id} />);
    expect(await screen.findByText("relations read-only")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Edit" })).not.toBeInTheDocument();
    expect(screen.queryByText("commands")).not.toBeInTheDocument();
    expect(screen.queryByText(/note form/)).not.toBeInTheDocument();
    expect(screen.getByText("files read-only")).toBeInTheDocument();
  });

  it("follows the item's capabilities, not just the caller's permissions", async () => {
    state.capabilities = { canUpdate: false, canAssign: false, canComment: true, canWriteInternal: false, canEscalate: false, canAttach: true };
    const { unmount } = await renderWithRouter(<WorkItemPage id={item.id} />);
    expect(await screen.findByText("note form public")).toBeInTheDocument();
    expect(screen.getByText("files public")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Edit" })).not.toBeInTheDocument();
    unmount();

    state.capabilities = { canUpdate: true, canAssign: true, canComment: true, canWriteInternal: true, canEscalate: true, canAttach: true };
    await renderWithRouter(<WorkItemPage id={item.id} />);
    expect(await screen.findByRole("button", { name: "Edit" })).toBeInTheDocument();
    expect(screen.getByText("commands")).toBeInTheDocument();
    expect(screen.getByText("relations editable")).toBeInTheDocument();
    expect(screen.getByText("note form internal")).toBeInTheDocument();
    expect(screen.getByText("files internal")).toBeInTheDocument();
    expect(screen.getByText("escalations allowed")).toBeInTheDocument();
  });

  it("narrows the timeline to notes or history for staff, not in the portal", async () => {
    const { unmount } = await renderWithRouter(<WorkItemPage id={item.id} />);
    await userEvent.click(await screen.findByRole("button", { name: "History" }));
    expect(state.shown.at(-1)).toBe("Changes");
    expect(screen.getByRole("button", { name: "History" })).toHaveAttribute("aria-pressed", "true");
    unmount();

    await renderWithRouter(<WorkItemPage id={item.id} portal />);
    expect(await screen.findByRole("heading", { name: "Timeline" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "History" })).not.toBeInTheDocument();
    expect(state.shown.at(-1)).toBe("All");
  });

  it("keeps escalations out of the portal", async () => {
    state.capabilities = { canUpdate: true, canAssign: true, canComment: true, canWriteInternal: true, canEscalate: true, canAttach: true };
    await renderWithRouter(<WorkItemPage id={item.id} portal />);
    expect(await screen.findByText("note form public")).toBeInTheDocument();
    expect(screen.queryByText(/escalations/)).not.toBeInTheDocument();
  });
});
