import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { ApiError } from "@/api/client";
import { ciCommandPatch, describePatch } from "@/workItemCommands/patchRows";
import { parseCiPatch, parsePatch } from "@/workItemCommands/workItemCommandModel";
import { editableFields } from "@/workItems/fieldCatalog";
import type { ResolvedType } from "@/api/client";
import { WorkItemCommands } from "@/workItems/WorkItemCommands";
import { CommandsPage } from "@/routes/CommandsPage";

const state = vi.hoisted(() => ({
  run: vi.fn(),
  saveCi: vi.fn(),
  ciActions: [] as unknown[],
  save: vi.fn(),
  runError: null as unknown,
  actions: [] as unknown[],
  permissions: ["people.read"],
}));

const choice = (key: string, label: string, parentKey: string | null = null) => ({ key, label, isActive: true, parentKey });
const coreField = (path: string, label: string, kind: string, extra: object = {}) => ({
  path, label, kind, listKey: null, parentPath: null, levels: [], maxLength: null, requiredToResolve: false, choices: [], notBeforePath: null, ...extra,
});
const incidentType = {
  key: "incident",
  lifecycle: { statuses: [{ key: "new", label: "New", isActive: true }, { key: "pending", label: "Pending", isActive: true }, { key: "old", label: "Old", isActive: false }] },
  coreFields: [
    coreField("category", "Category", "Choice", { choices: [choice("hardware", "Hardware"), choice("software", "Software")] }),
    coreField("subcategory", "Subcategory", "Choice", { parentPath: "category", choices: [choice("laptop", "Laptop", "hardware"), choice("email", "Email", "software")] }),
    coreField("majorIncident", "Major incident", "Boolean"),
  ],
  fields: [{ key: "tier", label: "Support tier", type: "Choice", options: [], maxLength: null, choices: [choice("gold", "Gold")] }],
};

const serverType = {
  key: "server",
  family: "ConfigurationItem",
  lifecycle: null,
  coreFields: [],
  fields: [{ key: "rack", label: "Rack", type: "Text", options: [], maxLength: 50, choices: [] }],
};

vi.mock("@/api/queries", () => ({
  useWorkItemCommandsForType: () => ({ data: state.actions }),
  useRunWorkItemCommand: () => ({
    isPending: false,
    mutate: (args: unknown, options: { onSuccess: () => void; onError: (error: unknown) => void }) => {
      state.run(args);
      if (state.runError) options.onError(state.runError);
      else options.onSuccess();
    },
  }),
  useWorkItemCommandRoles: () => ({ isPending: false, isError: false, data: [{ key: "agent", name: "Agent" }, { key: "team_lead", name: "Team Lead" }] }),
  useWorkItemCommands: () => ({ isPending: false, isError: false, data: state.actions }),
  useWorkItemCommand: () => ({ isPending: true }),
  useSaveWorkItemCommand: () => ({ mutate: state.save, isPending: false, isError: false, error: null }),
  useDeleteWorkItemCommand: () => ({ mutate: vi.fn(), isPending: false, isError: false }),
  useCiCommands: () => ({ isPending: false, isError: false, data: state.ciActions }),
  useCiCommand: () => ({ isPending: false, isError: false, data: { action: state.ciActions[0], etag: '"3"' } }),
  useSaveCiCommand: () => ({ mutate: state.saveCi, isPending: false, isError: false, error: null }),
  useDeleteCiCommand: () => ({ mutate: vi.fn(), isPending: false, isError: false }),
  useMe: () => ({ data: { permissions: state.permissions.map((permission) => ({ permission })) } }),
  useGroups: () => ({ isPending: false, isError: false, data: [{ id: "g1", key: "network", name: "Network team" }, { id: "g2", key: "desk", name: "Service desk" }] }),
  usePerson: () => ({ data: undefined }),
  usePeopleSearch: () => ({ data: undefined, isPending: false, isError: false }),
  useType: (key: string) => ({ isPending: false, isError: false, data: key === "server" ? serverType : incidentType }),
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
  roles: [] as string[],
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
  });

  it("accepts only what a configuration item command can set", () => {
    expect(parseCiPatch('{"status": "Retired", "ext": {"rack": null}}')).toHaveProperty("patch");
    expect(parseCiPatch('{"priority": 1, "name": "x"}')).toEqual({ error: "A command can't set priority or name on configuration items." });
    expect(parseCiPatch("{}")).toEqual({ error: "Set at least one field." });
    expect(ciCommandPatch.parse("{}")).toEqual({ patch: {} });
  });

  it("describes a patch by field and value names", () => {
    const fields = editableFields(incidentType as unknown as ResolvedType);
    const groups = new Map([["g1", "Network team"]]);
    const patch = { priority: 1, assignmentGroupId: "g1", assigneeId: null, majorIncident: true, unknown: "x", ext: { tier: "gold" } };
    expect(describePatch(patch, fields, groups)).toBe("Priority: P1, Assignment group: Network team, Assignee: cleared, Major incident: Yes, unknown: x, Support tier: Gold");
    expect(describePatch({ assignmentGroupId: "g9" }, fields, groups)).toBe("Assignment group: a chosen group");
  });
});

describe("WorkItemCommands", () => {
  beforeEach(() => {
    state.run.mockClear();
    state.runError = null;
    state.actions = [escalate];
  });

  it("runs a command with the item's ETag", async () => {
    render(<WorkItemCommands workItemId="w1" typeKey="incident" etag='"7"' />);
    await userEvent.click(screen.getByRole("button", { name: "Escalate" }));
    expect(state.run).toHaveBeenCalledWith({ key: "escalate", etag: '"7"', note: null });
  });

  it("offers a command's note for editing before running it", async () => {
    state.actions = [pendingVendor];
    const user = userEvent.setup();
    render(<WorkItemCommands workItemId="w1" typeKey="incident" etag='"7"' />);
    await user.click(screen.getByRole("button", { name: "Pending vendor" }));
    expect(state.run).not.toHaveBeenCalled();
    const note = screen.getByLabelText(/Internal note/);
    expect(note).toHaveValue("Waiting on the vendor.");
    await user.type(note, " Ticket 42.");
    await user.click(screen.getByRole("button", { name: "Apply “Pending vendor”" }));
    expect(state.run).toHaveBeenCalledWith({ key: "pending_vendor", etag: '"7"', note: "Waiting on the vendor. Ticket 42." });
    expect(screen.queryByRole("form")).not.toBeInTheDocument();
  });

  it("runs without a note when it's cleared, unless the note is all the command does", async () => {
    state.actions = [pendingVendor, chased];
    const user = userEvent.setup();
    render(<WorkItemCommands workItemId="w1" typeKey="incident" etag='"7"' />);
    await user.click(screen.getByRole("button", { name: "Pending vendor" }));
    await user.clear(screen.getByLabelText(/Internal note/));
    await user.click(screen.getByRole("button", { name: "Apply “Pending vendor”" }));
    expect(state.run).toHaveBeenLastCalledWith({ key: "pending_vendor", etag: '"7"', note: null });

    await user.click(screen.getByRole("button", { name: "Chased" }));
    expect(screen.getByLabelText(/Public note/)).toHaveValue("Chased the requester.");
    expect(screen.getByLabelText(/Public note/)).toBeRequired();
    await user.click(screen.getByRole("button", { name: "Apply “Chased”" }));
    expect(state.run).toHaveBeenLastCalledWith({ key: "chased", etag: '"7"', note: "Chased the requester." });
  });

  it("keeps the note being written when the command is refused", async () => {
    state.actions = [pendingVendor];
    state.runError = new ApiError(403, { title: "Forbidden", detail: "Internal notes need workitems.read_internal on this work item." });
    const user = userEvent.setup();
    render(<WorkItemCommands workItemId="w1" typeKey="incident" etag='"7"' />);
    await user.click(screen.getByRole("button", { name: "Pending vendor" }));
    await user.click(screen.getByRole("button", { name: "Apply “Pending vendor”" }));
    expect(screen.getByRole("alert")).toHaveTextContent("“Pending vendor” wasn't applied.");
    expect(screen.getByLabelText(/Internal note/)).toHaveValue("Waiting on the vendor.");
  });

  it("shows nothing without actions, and why one wasn't applied", async () => {
    state.actions = [];
    const { unmount } = render(<WorkItemCommands workItemId="w1" typeKey="incident" etag='"7"' />);
    expect(screen.queryByRole("group")).not.toBeInTheDocument();
    unmount();

    state.actions = [escalate];
    state.runError = new ApiError(412, { title: "Precondition failed" });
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
    expect(screen.getByRole("row", { name: /Escalate/ })).toHaveTextContent("Priority: P1, Assignment group: Network team");

    await user.click(screen.getByRole("button", { name: "New command" }));
    const form = screen.getByRole("form", { name: "New command" });
    await user.type(screen.getByLabelText("Key"), "pending_vendor");
    await user.type(screen.getByLabelText("Name"), "Pending vendor");
    await user.click(screen.getByRole("button", { name: "Edit as JSON" }));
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
        request: { key: "pending_vendor", name: "Pending vendor", typeKey: "incident", patch: { status: "pending" }, order: 0, isActive: true, noteTemplate: null, noteVisibility: "Internal", roles: [] },
        existing: undefined,
      },
      expect.anything(),
    );
  });

  it("creates and edits commands for configuration items", async () => {
    const retire = { id: "c1", key: "retire", typeKey: "server", name: "Retire", patch: { status: "Retired" }, order: 0, isActive: true, updatedAt: "", roles: ["agent"] };
    state.ciActions = [retire];
    const user = userEvent.setup();
    render(<CommandsPage />);
    expect(within(screen.getByRole("region", { name: "Configuration items" })).getByRole("row", { name: /Retire/ })).toHaveTextContent("Status: Retired");

    await user.click(screen.getByRole("button", { name: "New command" }));
    await user.type(screen.getByLabelText("Key"), "move");
    await user.type(screen.getByLabelText("Name"), "Move");
    await user.selectOptions(screen.getByLabelText("Type"), "Server");
    expect(screen.queryByLabelText(/Note \(optional\)/)).not.toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Save" }));
    expect(screen.getByRole("alert")).toHaveTextContent("Set at least one field.");
    const add = screen.getByLabelText("Add a field");
    expect(add).not.toHaveTextContent("Priority");
    await user.selectOptions(add, "Support group");
    await user.selectOptions(screen.getByLabelText("Support group value"), "Service desk");
    await user.selectOptions(add, "Rack");
    await user.type(screen.getByLabelText("Rack value"), "B2");
    await user.click(screen.getByRole("button", { name: "Save" }));
    expect(state.save).not.toHaveBeenCalled();
    expect(state.saveCi).toHaveBeenLastCalledWith(
      { request: { key: "move", name: "Move", typeKey: "server", patch: { ownerGroupId: "g2", ext: { rack: "B2" } }, order: 0, isActive: true, roles: [] }, existing: undefined },
      expect.anything(),
    );
    await user.click(screen.getByRole("button", { name: "Cancel" }));

    // An existing one stays a configuration item command, with its version and roles.
    await user.click(screen.getByRole("button", { name: "Edit Retire" }));
    expect(screen.queryByRole("option", { name: "Incident" })).not.toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Save" }));
    expect(state.saveCi).toHaveBeenLastCalledWith(
      expect.objectContaining({ request: expect.objectContaining({ patch: { status: "Retired" }, roles: ["agent"] }), existing: { etag: '"3"' } }),
      expect.anything(),
    );
    state.ciActions = [];
  });

  it("limits a command to roles, and says who can run each", async () => {
    state.actions = [{ ...escalate, roles: ["team_lead", "gone"] }];
    const user = userEvent.setup();
    render(<CommandsPage />);
    expect(screen.getByRole("row", { name: /Escalate/ })).toHaveTextContent("Team Lead, gone");
    await user.click(screen.getByRole("button", { name: "New command" }));
    await user.type(screen.getByLabelText("Key"), "chased");
    await user.type(screen.getByLabelText("Name"), "Chased");
    await user.type(screen.getByLabelText(/Note \(optional\)/), "Chased.");
    expect(screen.getByText(/Everyone who can edit the item can run it/)).toBeInTheDocument();
    await user.click(screen.getByLabelText("Agent"));
    await user.click(screen.getByLabelText("Team Lead"));
    await user.click(screen.getByLabelText("Agent"));
    await user.click(screen.getByRole("button", { name: "Save" }));
    expect(state.save).toHaveBeenCalledWith(expect.objectContaining({ request: expect.objectContaining({ roles: ["team_lead"] }) }), expect.anything());
  });

  it("saves a note-only action with its visibility", async () => {
    const user = userEvent.setup();
    render(<CommandsPage />);
    await user.click(screen.getByRole("button", { name: "New command" }));
    await user.type(screen.getByLabelText("Key"), "chased");
    await user.type(screen.getByLabelText("Name"), "Chased");
    await user.type(screen.getByLabelText(/Note \(optional\)/), "Chased the requester.");
    await user.selectOptions(screen.getByLabelText("Note visibility"), "Public");
    await user.click(screen.getByRole("button", { name: "Save" }));
    expect(state.save).toHaveBeenCalledWith(
      expect.objectContaining({ request: expect.objectContaining({ patch: {}, noteTemplate: "Chased the requester.", noteVisibility: "Public" }) }),
      expect.anything(),
    );
  });

  const openNew = async () => {
    const user = userEvent.setup();
    render(<CommandsPage />);
    await user.click(screen.getByRole("button", { name: "New command" }));
    await user.type(screen.getByLabelText("Key"), "to_network");
    await user.type(screen.getByLabelText("Name"), "To network");
    return user;
  };
  const savedPatch = () => (state.save.mock.calls[0][0] as { request: { patch: unknown } }).request.patch;

  it("builds the patch from named fields and values", async () => {
    const user = await openNew();
    const add = screen.getByLabelText("Add a field");
    await user.selectOptions(add, "Assignment group");
    await user.selectOptions(screen.getByLabelText("Assignment group value"), "Network team");
    await user.selectOptions(add, "Priority");
    await user.selectOptions(screen.getByLabelText("Priority value"), "P2");
    await user.selectOptions(add, "Major incident");
    await user.selectOptions(screen.getByLabelText("Major incident value"), "No");
    await user.selectOptions(add, "Support tier");
    await user.selectOptions(screen.getByLabelText("Support tier value"), "Gold");
    await user.selectOptions(add, "Assignee");
    await user.click(screen.getByLabelText("Clear Assignee"));
    await user.selectOptions(add, "Status");
    expect(screen.queryByLabelText("Clear Status")).not.toBeInTheDocument();
    expect(screen.getByLabelText("Status value")).not.toHaveTextContent("Old");
    await user.click(screen.getByRole("button", { name: "Remove Status" }));
    await user.click(screen.getByRole("button", { name: "Save" }));
    expect(savedPatch()).toEqual({ assignmentGroupId: "g1", priority: 2, majorIncident: false, assigneeId: null, ext: { tier: "gold" } });
  });

  it("won't save a field without a value", async () => {
    const user = await openNew();
    await user.selectOptions(screen.getByLabelText("Add a field"), "Category");
    await user.click(screen.getByRole("button", { name: "Save" }));
    expect(screen.getByRole("alert")).toHaveTextContent("Choose a value for Category, or remove it.");
    expect(state.save).not.toHaveBeenCalled();
  });

  it("drops a subcategory that doesn't belong to the new category", async () => {
    const user = await openNew();
    const add = screen.getByLabelText("Add a field");
    await user.selectOptions(add, "Subcategory");
    await user.selectOptions(screen.getByLabelText("Subcategory value"), "Email");
    await user.selectOptions(add, "Category");
    await user.selectOptions(screen.getByLabelText("Category value"), "Hardware");
    expect(screen.getByLabelText("Subcategory value")).toHaveValue("");
    expect(screen.getByLabelText("Subcategory value")).not.toHaveTextContent("Email");
  });

  it("switches to JSON and back, keeping values the builder has no input for", async () => {
    const user = await openNew();
    await user.click(screen.getByRole("button", { name: "Edit as JSON" }));
    const json = screen.getByLabelText(/Fields to set/);
    await user.clear(json);
    expect(screen.getByRole("button", { name: "Use the builder" })).toBeEnabled();
    await user.type(json, '{{"title"');
    expect(screen.getByRole("button", { name: "Use the builder" })).toBeDisabled();
    await user.clear(json);
    await user.type(json, '{{"priority": 3, "ext": {{"other": {{"a": 1}}}');
    await user.click(screen.getByRole("button", { name: "Use the builder" }));
    expect(screen.getByLabelText("Priority value")).toHaveValue("3");
    expect(screen.getByText('{"a":1}')).toBeInTheDocument();
    await user.selectOptions(screen.getByLabelText("Priority value"), "P1");
    await user.click(screen.getByRole("button", { name: "Save" }));
    expect(savedPatch()).toEqual({ priority: 1, ext: { other: { a: 1 } } });
  });

  it("asks for a group id when groups can't be listed", async () => {
    state.permissions = [];
    const user = await openNew();
    await user.selectOptions(screen.getByLabelText("Add a field"), "Assignment group");
    await user.type(screen.getByLabelText("Assignment group value"), "g9");
    await user.click(screen.getByRole("button", { name: "Save" }));
    expect(savedPatch()).toEqual({ assignmentGroupId: "g9" });
    state.permissions = ["people.read"];
  });
});
