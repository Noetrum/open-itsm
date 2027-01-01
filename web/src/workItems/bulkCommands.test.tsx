import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState } from "react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { ConfirmDialog } from "@/components/ui/ConfirmDialog";
import { WorkItemsPage } from "@/routes/WorkItemsPage";
import { renderWithRouter } from "@/test/renderWithRouter";
import type { ListSearch } from "@/workItems/listSearch";

const state = vi.hoisted(() => ({
  permissions: ["workitems.update", "workitems.bulk_update"],
  commands: [] as unknown[],
  previewed: vi.fn(),
  ran: vi.fn(),
  preview: { total: 0, items: [] as { id: string; number: string; title: string }[], otherType: 0, notAllowed: 0 },
  result: { applied: 0, skipped: 0, items: [] as unknown[] } as Record<string, unknown>,
  runs: [] as unknown[],
  undone: vi.fn(),
  undoResult: { applied: 0, skipped: 0, items: [] as unknown[] },
}));

const row = (n: number) => ({ id: `w${n}`, number: `INC-${n}`, typeKey: "incident", title: `Ticket ${n}`, statusLabel: "New", stateCategory: "New", priority: 3, updatedAt: "2026-12-01T10:00:00Z" });
const command = { key: "escalate", typeKey: "incident", name: "Escalate", patch: { priority: 1 }, noteTemplate: "Escalated.", noteVisibility: "Internal", roles: [] };

vi.mock("@/api/queries", async () => {
  const { useMutation } = await import("@tanstack/react-query");
  return {
    exportWorkItems: vi.fn(),
    useWorkItemSlas: () => ({ byItem: new Map(), isPending: false, isError: false }),
    useMe: () => ({ data: { permissions: state.permissions.map((permission) => ({ permission })) } }),
    useTypes: () => ({ data: [
      { key: "work_item", name: "Work item", family: "WorkItem", parentKey: null, isAbstract: true, isCore: true },
      { key: "incident", name: "Incident", family: "WorkItem", parentKey: "work_item", isAbstract: false, isCore: true },
      { key: "server", name: "Server", family: "ConfigurationItem", parentKey: null, isAbstract: false, isCore: true },
    ] }),
    useType: () => ({ data: { name: "Incident", lifecycle: null, coreFields: [], fields: [] } }),
    useTypesByKey: () => [],
    useListColumns: () => ({ data: undefined }),
    useChooseListColumns: () => ({ mutate: vi.fn(), error: null }),
    useGroups: () => ({ isPending: true }),
    usePerson: () => ({ data: undefined }),
    usePeopleSearch: () => ({ data: undefined }),
    useMyPerson: () => ({ isPending: false, data: { id: "me" } }),
    useSavedViews: () => ({ data: [] }),
    useSaveView: () => ({ mutate: vi.fn(), reset: vi.fn(), error: null }),
    useDeleteView: () => ({ mutate: vi.fn(), reset: vi.fn(), error: null }),
    useWorkItems: () => ({ isPending: false, isError: false, data: { pages: [{ items: [row(1), row(2), row(3)] }] }, hasNextPage: false }),
    useMyWorkItemCommands: () => ({ data: state.commands }),
    useWorkItemBulkRuns: () => ({ data: state.runs, isError: false }),
    useUndoWorkItemBulkRun: () => useMutation({ mutationFn: (runId: string) => (state.undone(runId), Promise.resolve(state.undoResult)) }),
    usePreviewWorkItemCommand: () => useMutation({ mutationFn: (args: unknown) => (state.previewed(args), Promise.resolve(state.preview)) }),
    usePreviewWorkItemBulkUpdate: () => useMutation({ mutationFn: (args: unknown) => (state.previewed(args), Promise.resolve(state.preview)) }),
    useBulkUpdateWorkItems: () => useMutation({ mutationFn: (args: unknown) => (state.ran(args), Promise.resolve(state.result)) }),
    useRunWorkItemCommandOnMany: () => useMutation({ mutationFn: (args: unknown) => (state.ran(args), Promise.resolve(state.result)) }),
  };
});

function Page() {
  const [search, setSearch] = useState<ListSearch>({});
  const [client] = useState(() => new QueryClient());
  return (
    <QueryClientProvider client={client}>
      <button onClick={() => setSearch({ q: "vpn" })}>Search vpn</button>
      <ConfirmDialog />
      <WorkItemsPage search={search} onSearchChange={setSearch} />
    </QueryClientProvider>
  );
}

describe("running a command on the list", () => {
  beforeEach(() => {
    state.previewed.mockClear();
    state.ran.mockClear();
    state.undone.mockClear();
    state.runs = [];
    state.permissions = ["workitems.update", "workitems.bulk_update"];
    state.commands = [command];
  });

  it("offers a bulk update only to people who may make one", async () => {
    state.permissions = ["workitems.update"];
    await renderWithRouter(<Page />);
    expect(await screen.findByRole("button", { name: "Run a command" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /Bulk update/ })).not.toBeInTheDocument();
  });

  it("runs on the ticked items after showing which ones it can change, and reports the skipped", async () => {
    state.preview = { total: 2, items: [{ id: "w1", number: "INC-1", title: "Ticket 1" }], otherType: 0, notAllowed: 1 };
    state.result = { applied: 0, skipped: 1, items: [{ id: "w1", number: "INC-1", outcome: "Skipped", reason: "It's closed." }] };
    const user = userEvent.setup();
    await renderWithRouter(<Page />);
    await user.click(await screen.findByLabelText("Select INC-1"));
    await user.click(screen.getByLabelText("Select INC-3"));
    await user.click(screen.getByRole("button", { name: "Run a command (2 selected)" }));
    await user.selectOptions(screen.getByLabelText("Command"), "Incident: Escalate");
    await user.click(screen.getByRole("button", { name: "Check" }));
    expect(state.previewed).toHaveBeenCalledWith({ key: "escalate", request: { workItemIds: ["w1", "w3"] } });

    expect(await screen.findByText("“Escalate” will be run on 1 work item of 2.")).toBeInTheDocument();
    expect(screen.getByText(/1 work item you can't change/)).toBeInTheDocument();
    expect(state.ran).not.toHaveBeenCalled();
    await user.type(screen.getByLabelText(/Internal note/), " Urgent.");
    await user.click(screen.getByRole("button", { name: "Run on 1 work item" }));
    expect(state.ran).toHaveBeenCalledWith({ key: "escalate", request: { workItemIds: ["w1"], note: "Escalated. Urgent." } });

    const skipped = await screen.findByRole("list", { name: "Skipped" });
    expect(within(skipped).getByRole("link", { name: "INC-1" })).toBeInTheDocument();
    expect(skipped).toHaveTextContent("It's closed.");
    expect(screen.getByLabelText("Select INC-1")).not.toBeChecked();
  });

  it("undoes a run after asking, and says what was left as it is", async () => {
    state.preview = { total: 2, items: [{ id: "w1", number: "INC-1", title: "Ticket 1" }, { id: "w2", number: "INC-2", title: "Ticket 2" }], otherType: 0, notAllowed: 0 };
    state.result = { applied: 2, skipped: 0, items: [], runId: "run1" };
    state.undoResult = {
      applied: 2,
      skipped: 0,
      items: [
        { id: "w1", number: "INC-1", outcome: "Applied", reason: null },
        { id: "w2", number: "INC-2", outcome: "Applied", reason: "Changed again since, so left as it is: priority." },
      ],
    };
    const user = userEvent.setup();
    await renderWithRouter(<Page />);
    await user.click(await screen.findByLabelText("Select every work item shown"));
    await user.click(screen.getByRole("button", { name: "Run a command (3 selected)" }));
    await user.selectOptions(screen.getByLabelText("Command"), "Incident: Escalate");
    await user.click(screen.getByRole("button", { name: "Check" }));
    await user.click(await screen.findByRole("button", { name: "Run on 2 work items" }));

    await user.click(await screen.findByRole("button", { name: "Undo" }));
    const dialog = await screen.findByRole("dialog", { name: "Undo “Escalate” on 2 work items?" });
    expect(state.undone).not.toHaveBeenCalled();
    await user.click(within(dialog).getByRole("button", { name: "Undo" }));
    expect(await screen.findByText("2 work items were put back.")).toBeInTheDocument();
    expect(state.undone).toHaveBeenCalledWith("run1");
    const left = screen.getByRole("list", { name: "Left as they are" });
    expect(within(left).getAllByRole("listitem")).toHaveLength(1);
    expect(left).toHaveTextContent("INC-2: Changed again since, so left as it is: priority.");
  });

  it("offers earlier runs to undo, only to people who may bulk update", async () => {
    const earlier = { startedAt: "2026-12-30T10:00:00Z", startedBy: "Sam", isMine: true, changed: 3 };
    state.runs = [
      { ...earlier, id: "r1", name: "Escalate", undone: 1, isMine: false },
      { ...earlier, id: "r2", name: "Bulk update", undone: 3 },
    ];
    state.undoResult = { applied: 0, skipped: 2, items: [{ id: "w1", number: null, outcome: "Skipped", reason: "Work item not found." }] };
    const user = userEvent.setup();
    await renderWithRouter(<Page />);
    await user.click(await screen.findByRole("button", { name: "Bulk update" }));
    await user.click(screen.getByRole("button", { name: "Undo an earlier one" }));
    const list = screen.getByRole("list", { name: "Earlier bulk changes" });
    expect(list).toHaveTextContent(/Escalate on 3 work items, .*, by Sam \(1 undone\)/);
    await user.click(within(list).getByRole("button", { name: /^Undo Escalate/ }));
    await user.click(within(await screen.findByRole("dialog", { name: "Undo “Escalate” on 2 work items?" })).getByRole("button", { name: "Undo" }));
    expect(await screen.findByText("Nothing was put back. 2 work items were skipped.")).toBeInTheDocument();
    expect(state.undone).toHaveBeenCalledWith("r1");
  });

  it("leaves undoing out for people who may only run commands", async () => {
    state.permissions = ["workitems.update"];
    const user = userEvent.setup();
    await renderWithRouter(<Page />);
    await user.click(await screen.findByRole("button", { name: "Run a command" }));
    expect(screen.queryByRole("button", { name: "Undo an earlier one" })).not.toBeInTheDocument();
  });

  it("runs on everything the search matches, and a new search drops the ticks and the open command", async () => {
    state.preview = { total: 0, items: [], otherType: 0, notAllowed: 0 };
    const user = userEvent.setup();
    await renderWithRouter(<Page />);
    await user.click(await screen.findByLabelText("Select every work item shown"));
    await user.click(screen.getByRole("button", { name: "Run a command (3 selected)" }));
    await user.click(screen.getByRole("button", { name: "Search vpn" }));
    expect(screen.queryByLabelText("Command")).not.toBeInTheDocument();
    expect(screen.getByLabelText("Select INC-2")).not.toBeChecked();

    await user.click(screen.getByRole("button", { name: "Run a command" }));
    await user.selectOptions(screen.getByLabelText("Command"), "Incident: Escalate");
    await user.click(screen.getByRole("button", { name: "Check" }));
    expect(state.previewed).toHaveBeenCalledWith({ key: "escalate", request: { filter: null, q: "vpn" } });
    expect(await screen.findByText(/can't be run on any/)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^Run on/ })).not.toBeInTheDocument();
  });

  it("sets fields chosen on the spot, with a note, when there are no commands at all", async () => {
    state.commands = [];
    state.preview = { total: 3, items: [{ id: "w1", number: "INC-1", title: "Ticket 1" }, { id: "w2", number: "INC-2", title: "Ticket 2" }], otherType: 1, notAllowed: 0 };
    state.result = { applied: 2, skipped: 0, items: [] };
    const user = userEvent.setup();
    await renderWithRouter(<Page />);
    await user.click(await screen.findByRole("button", { name: "Bulk update" }));
    expect(screen.queryByRole("button", { name: /Run a command/ })).not.toBeInTheDocument();
    expect(screen.queryByRole("option", { name: "Server" })).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Check" })).toBeDisabled();
    await user.selectOptions(screen.getByLabelText("Of type"), "Incident");
    await user.selectOptions(screen.getByLabelText("Add a field"), "Priority");
    expect(screen.getByRole("button", { name: "Check" })).toBeDisabled();
    await user.selectOptions(screen.getByLabelText("Priority value"), "P1");
    await user.selectOptions(screen.getByLabelText("Add a field"), "Title");
    await user.type(screen.getByLabelText("Title value"), "Mail outage");
    await user.type(screen.getByLabelText(/^Note to add/), "Merged.");
    await user.click(screen.getByRole("button", { name: "Check" }));
    expect(state.previewed).toHaveBeenCalledWith({ typeKey: "incident", filter: null, q: null });

    expect(await screen.findByText("The update will be made on 2 work items of 3.")).toBeInTheDocument();
    expect(screen.getByText("Priority: P1, Title: Mail outage")).toBeInTheDocument();
    expect(screen.getByText("Adds an internal note:")).toBeInTheDocument();
    expect(screen.getByLabelText("Note to add")).toHaveTextContent("Merged.");
    expect(state.ran).not.toHaveBeenCalled();
    // Going back finds it as it was.
    await user.click(screen.getByRole("button", { name: "Back" }));
    expect(screen.getByLabelText("Title value")).toHaveValue("Mail outage");
    await user.click(screen.getByRole("button", { name: "Check" }));
    await user.click(await screen.findByRole("button", { name: "Update 2 work items" }));
    expect(state.ran).toHaveBeenCalledWith({ typeKey: "incident", workItemIds: ["w1", "w2"], patch: { priority: 1, title: "Mail outage" }, note: "Merged.", noteVisibility: "Internal" });
    expect(await screen.findByText("The update was applied to 2 work items.")).toBeInTheDocument();
  });

  it("says before a bulk update that the requester will see the note", async () => {
    state.preview = { total: 1, items: [{ id: "w1", number: "INC-1", title: "Ticket 1" }], otherType: 0, notAllowed: 0 };
    const user = userEvent.setup();
    await renderWithRouter(<Page />);
    await user.click(await screen.findByRole("button", { name: "Bulk update" }));
    await user.type(screen.getByLabelText(/^Note to add/), "Vendor is late.");
    await user.selectOptions(screen.getByLabelText("Who sees the note"), "Public");
    await user.click(screen.getByRole("button", { name: "Check" }));
    expect(await screen.findByText("Adds a public note, which the requester sees:")).toBeInTheDocument();
    expect(screen.getByLabelText("Note to add")).toHaveTextContent("Vendor is late.");
  });

  it("doesn't wait for the value of a field that went with the type, and says when there's too much text", async () => {
    const user = userEvent.setup();
    await renderWithRouter(<Page />);
    await user.click(await screen.findByRole("button", { name: "Bulk update" }));
    await user.type(screen.getByLabelText(/^Note to add/), "Merged.");
    await user.selectOptions(screen.getByLabelText("Of type"), "Incident");
    await user.selectOptions(screen.getByLabelText("Add a field"), "Priority");
    expect(screen.getByText("Choose a value for Priority.")).toBeInTheDocument();
    await user.selectOptions(screen.getByLabelText("Of type"), "Work item");
    expect(screen.queryByText(/Choose a value for/)).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Check" })).toBeEnabled();

    await user.selectOptions(screen.getByLabelText("Add a field"), "Description");
    fireEvent.change(screen.getByLabelText("Description value"), { target: { value: "d".repeat(32_000) } });
    expect(screen.getByRole("button", { name: "Check" })).toBeEnabled();
    fireEvent.change(screen.getByLabelText("Description value"), { target: { value: "d".repeat(64_001) } });
    expect(screen.getByRole("alert")).toHaveTextContent("too much text");
    expect(screen.getByRole("button", { name: "Check" })).toBeDisabled();
  });

  it("isn't offered to people who can't change work items", async () => {
    state.permissions = [];
    await renderWithRouter(<Page />);
    expect(await screen.findByText("INC-1")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /Run a command/ })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /Bulk update/ })).not.toBeInTheDocument();
    expect(screen.queryByRole("checkbox")).not.toBeInTheDocument();
  });
});
