import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import type { ResolvedType } from "@/api/client";
import type { AutomationRule } from "@/api/queries";
import { emptyDraft } from "./actionModel";
import { RuleForm } from "./RuleForm";
import { buildRequest } from "./ruleModel";

const group = "0197f3f0-0000-7000-8000-0000000000b1";
const state = vi.hoisted(() => ({ type: undefined as unknown }));
vi.mock("@/api/queries", () => ({
  useMe: () => ({ data: { permissions: [{ permission: "people.read" }] } }),
  useMyPerson: () => ({ data: undefined }),
  useTypes: () => ({
    data: [
      { key: "work_item", name: "Work item", family: "WorkItem", parentKey: null, isAbstract: true, isCore: true },
      { key: "incident", name: "Incident", family: "WorkItem", parentKey: "work_item", isAbstract: false, isCore: true },
      { key: "task", name: "Task", family: "WorkItem", parentKey: "work_item", isAbstract: false, isCore: true },
    ],
  }),
  useType: () => ({ isPending: false, isError: false, data: state.type }),
  useGroups: () => ({ isPending: false, isError: false, data: [{ id: group, name: "Network team" }] }),
  usePerson: () => ({ data: undefined }),
  usePeopleSearch: () => ({ data: undefined, isPending: false, isError: false }),
}));

const incident: ResolvedType = {
  key: "incident",
  name: "Incident",
  description: null,
  family: "WorkItem",
  parentKey: "work_item",
  isAbstract: false,
  isCore: true,
  lineage: ["work_item", "incident"],
  fields: [],
  rules: [],
  warnings: [],
  coreFields: [],
  lifecycle: {
    declaredOn: "work_item",
    isCore: true,
    statusListKey: "work_item_status",
    initialStatus: "new",
    statuses: [
      { key: "new", label: "New", stateCategory: "New", sortOrder: 0, isActive: true },
      { key: "in_progress", label: "In progress", stateCategory: "Active", sortOrder: 1, isActive: true },
      { key: "retired", label: "Retired", stateCategory: "Closed", sortOrder: 2, isActive: false },
    ],
    transitions: {},
  },
};

state.type = incident;

const base = {
  key: "escalate_p1",
  name: "Escalate P1",
  description: "",
  typeKey: "incident",
  triggers: ["workitem.created"],
  isEnabled: true,
  order: "",
  condition: null,
  conditionValid: true,
  drafts: [{ ...emptyDraft("SetStatus"), status: "in_progress" }],
};

describe("buildRequest", () => {
  it("builds the request a valid form describes", () => {
    expect(buildRequest(base)).toEqual({
      request: {
        key: "escalate_p1",
        name: "Escalate P1",
        description: null,
        typeKey: "incident",
        triggers: ["workitem.created"],
        condition: null,
        actions: [{ kind: "SetStatus", status: "in_progress" }],
        isEnabled: true,
        order: 0,
      },
    });
  });

  it.each([
    [{ key: "x" }, "Key must be 2-63"],
    [{ key: "Escalate" }, "Key must be 2-63"],
    [{ name: " " }, "Name is required."],
    [{ triggers: [] }, "Choose at least one trigger."],
    [{ conditionValid: false }, "Fix the condition first."],
    [{ drafts: [] }, "Add at least one action."],
    [{ drafts: [{ ...emptyDraft("SetFields"), assignments: "nope" }] }, "Action 1: Assignments must be a JSON object."],
    [{ order: "1.5" }, "Order must be a whole number."],
    [{ schedule: { everyMinutes: "5", filter: "{}" } }, "Run every 15 to 10080 minutes."],
    [{ schedule: { everyMinutes: "60.5", filter: "{}" } }, "Run every 15 to 10080 minutes."],
    [{ schedule: { everyMinutes: "60", filter: "[1]" } }, "The filter must be a JSON Logic object."],
    [{ schedule: { everyMinutes: "60", filter: "{" } }, "The filter must be a JSON Logic object."],
    [{ schedule: { everyMinutes: "60", filter: "{}", repeatEveryMinutes: "30" } }, "Repeat every 60 to 43200 minutes"],
    [{ schedule: { everyMinutes: "60", filter: "{}", repeatEveryMinutes: "50000" } }, "Repeat every 60 to 43200 minutes"],
  ])("refuses %j", (change, message) => {
    const result = buildRequest({ ...base, ...change });
    expect("error" in result && result.error).toContain(message);
  });
});

describe("buildRequest for scheduled rules", () => {
  it("sends the schedule trigger alone and no condition, whatever the event fields hold", () => {
    const filter = { "==": [{ var: "priority" }, 2] };
    const result = buildRequest({
      ...base,
      triggers: ["workitem.updated"],
      condition: { "==": [{ var: "title" }, "x"] },
      conditionValid: false,
      schedule: { everyMinutes: "60", filter: JSON.stringify(filter) },
    });
    expect("request" in result && result.request).toMatchObject({ triggers: ["schedule"], condition: null, schedule: { everyMinutes: 60, filter, repeatEveryMinutes: null } });

    const repeating = buildRequest({ ...base, triggers: ["schedule"], schedule: { everyMinutes: "60", filter: JSON.stringify(filter), repeatEveryMinutes: " 1440 " } });
    expect("request" in repeating && repeating.request.schedule?.repeatEveryMinutes).toBe(1440);
  });
});

describe("RuleForm", () => {
  it("creates and reopens a scheduled rule", async () => {
    const user = userEvent.setup();
    const onSubmit = vi.fn();
    render(<RuleForm type={incident} onTypeKeyChange={vi.fn()} submitting={false} serverErrors={{}} onSubmit={onSubmit} />);

    await user.type(screen.getByLabelText("Key"), "nudge");
    await user.type(screen.getByLabelText("Name"), "Nudge");
    await user.click(screen.getByLabelText("On a schedule"));
    expect(screen.queryByText("Only if")).not.toBeInTheDocument();
    await user.clear(screen.getByLabelText("Every (minutes)"));
    await user.type(screen.getByLabelText("Every (minutes)"), "120");
    await user.type(screen.getByLabelText(/Act again on unchanged items/), "1440");
    await user.click(screen.getByRole("button", { name: "Add action" }));
    await user.selectOptions(screen.getByLabelText("Action 1 kind"), "SetStatus");
    await user.selectOptions(screen.getByLabelText("Status"), "in_progress");
    await user.click(screen.getByRole("button", { name: "Create rule" }));

    const request = onSubmit.mock.calls[0]?.[0] as AutomationRule;
    expect(request.triggers).toEqual(["schedule"]);
    expect(request.schedule?.everyMinutes).toBe(120);
    expect(request.schedule?.repeatEveryMinutes).toBe(1440);
    expect(JSON.stringify(request.schedule?.filter)).toContain('"ago":[3,"days"]');
  });

  it("opens a saved scheduled rule in schedule mode", () => {
    const rule = {
      key: "nudge",
      name: "Nudge",
      description: null,
      isEnabled: true,
      typeKey: "incident",
      triggers: ["schedule"],
      condition: null,
      actions: [{ kind: "SetStatus", status: "in_progress" }],
      order: 0,
      schedule: { everyMinutes: 30, filter: { "==": [{ var: "priority" }, 1] } },
    } as AutomationRule;
    render(<RuleForm initial={rule} type={incident} onTypeKeyChange={vi.fn()} submitting={false} serverErrors={{}} onSubmit={vi.fn()} />);
    expect(screen.getByLabelText("On a schedule")).toBeChecked();
    expect(screen.getByLabelText("Every (minutes)")).toHaveValue(30);
    expect(screen.getByLabelText("Condition 1 field")).toHaveValue("priority");
    expect(screen.getByLabelText("Condition 1 value")).toHaveValue("1");
    // Schedules run without anyone's access to tickets, so what tickets say isn't offered.
    expect(within(screen.getByLabelText("Condition 1 field")).queryByRole("option", { name: "Title" })).not.toBeInTheDocument();
    expect(screen.queryByLabelText("Work item type")).not.toBeInTheDocument();
  });

  it("creates a rule from the condition builder and action editor", async () => {
    const user = userEvent.setup();
    const onSubmit = vi.fn();
    render(<RuleForm type={incident} onTypeKeyChange={vi.fn()} submitting={false} serverErrors={{}} onSubmit={onSubmit} />);

    await user.type(screen.getByLabelText("Key"), "start_work");
    await user.type(screen.getByLabelText("Name"), "Start work on urgent items");
    await user.click(screen.getByLabelText("Updated"));
    await user.click(screen.getByRole("button", { name: "Add condition" }));
    await user.selectOptions(screen.getByLabelText("Condition 1 field"), "priority");
    await user.selectOptions(screen.getByLabelText("Condition 1 operator"), "<=");
    await user.type(screen.getByLabelText("Condition 1 value"), "2");
    await user.click(screen.getByRole("button", { name: "Add action" }));
    await user.selectOptions(screen.getByLabelText("Action 1 kind"), "SetStatus");

    // Inactive statuses aren't offered.
    expect(screen.queryByRole("option", { name: "Retired" })).not.toBeInTheDocument();
    await user.selectOptions(screen.getByLabelText("Status"), "in_progress");
    await user.click(screen.getByRole("button", { name: "Create rule" }));

    expect(onSubmit).toHaveBeenCalledWith({
      key: "start_work",
      name: "Start work on urgent items",
      description: null,
      typeKey: "incident",
      triggers: ["workitem.created", "workitem.updated"],
      condition: { "<=": [{ var: "priority" }, 2] },
      actions: [{ kind: "SetStatus", status: "in_progress" }],
      isEnabled: true,
      order: 0,
    });
  });

  it("edits note, notify and webhook actions", async () => {
    const user = userEvent.setup();
    const onSubmit = vi.fn();
    const targets = [
      { id: "0197f3f0-0000-7000-8000-0000000000a1", name: "Ops bridge", isActive: true },
      { id: "0197f3f0-0000-7000-8000-0000000000a2", name: "Old pager", isActive: false },
    ];
    render(<RuleForm type={incident} webhookTargets={targets} onTypeKeyChange={vi.fn()} submitting={false} serverErrors={{}} onSubmit={onSubmit} />);

    await user.type(screen.getByLabelText("Key"), "tell_people");
    await user.type(screen.getByLabelText("Name"), "Tell people");
    for (const kind of ["AddNote", "Notify", "CallWebhook"]) {
      await user.click(screen.getByRole("button", { name: "Add action" }));
      const n = screen.getAllByLabelText(/Action \d kind/).length;
      await user.selectOptions(screen.getByLabelText(`Action ${n} kind`), kind);
    }

    await user.selectOptions(screen.getByLabelText("Visibility"), "Public");
    await user.type(screen.getByLabelText("Note"), "We have your request");
    await user.click(screen.getByLabelText("Requester"));
    await user.click(screen.getByLabelText("Assignment group members"));
    await user.click(screen.getByLabelText("Requester"));
    await user.click(screen.getByLabelText("Assignee"));
    await user.type(screen.getByLabelText("Message"), "Heads up");
    expect(screen.getByRole("option", { name: "Old pager (inactive)" })).toBeInTheDocument();
    await user.selectOptions(screen.getByLabelText("Webhook"), "Ops bridge");
    await user.click(screen.getByRole("button", { name: "Create rule" }));

    expect(onSubmit).toHaveBeenCalledWith(
      expect.objectContaining({
        actions: [
          { kind: "AddNote", body: "We have your request", visibility: "Public" },
          { kind: "Notify", recipients: ["AssignmentGroup", "Assignee"], message: "Heads up" },
          { kind: "CallWebhook", webhookId: targets[0].id },
        ],
      }),
    );
  });

  it("explains why it won't submit, and shows server errors by path", async () => {
    const user = userEvent.setup();
    const onSubmit = vi.fn();
    render(
      <RuleForm
        type={incident}
        onTypeKeyChange={vi.fn()}
        submitting={false}
        serverErrors={{ "actions[0].status": "Status 'gone' isn't in the lifecycle." }}
        onSubmit={onSubmit}
      />,
    );

    await user.click(screen.getByRole("button", { name: "Create rule" }));

    expect(onSubmit).not.toHaveBeenCalled();
    expect(screen.getByRole("alert")).toHaveTextContent("Key must be 2-63");
    expect(screen.getByRole("alert")).toHaveTextContent("actions[0].status: Status 'gone' isn't in the lifecycle.");
  });

  it("edits an existing rule without changing its key, and keeps complex conditions as JSON", async () => {
    const user = userEvent.setup();
    const onSubmit = vi.fn();
    const rule: AutomationRule = {
      key: "nested",
      name: "Nested",
      description: "Keeps its condition",
      isEnabled: false,
      typeKey: "incident",
      triggers: ["workitem.updated"],
      condition: { and: [{ or: [{ "==": [{ var: "priority" }, 1] }, { "==": [{ var: "priority" }, 2] }] }] },
      actions: [{ kind: "Assign", assignmentGroupId: "0197f3f0-0000-7000-8000-000000000001", assigneeId: null }],
      order: 5,
    };
    render(<RuleForm initial={rule} type={incident} onTypeKeyChange={vi.fn()} submitting={false} serverErrors={{}} onSubmit={onSubmit} />);

    expect(screen.getByLabelText("Key")).toBeDisabled();
    expect(screen.getByLabelText("Condition (JSON Logic)")).toBeInTheDocument();
    await user.clear(screen.getByLabelText("Name"));
    await user.type(screen.getByLabelText("Name"), "Renamed");
    await user.click(screen.getByRole("button", { name: "Save rule" }));

    expect(onSubmit).toHaveBeenCalledWith({ ...rule, name: "Renamed" });
  });

  it("hands the tester the current draft, or nothing while it's invalid", async () => {
    const user = userEvent.setup();
    const renderTester = vi.fn(() => null);
    render(<RuleForm type={incident} onTypeKeyChange={vi.fn()} submitting={false} serverErrors={{}} onSubmit={vi.fn()} renderTester={renderTester} />);

    expect(renderTester).toHaveBeenLastCalledWith(undefined);

    await user.type(screen.getByLabelText("Key"), "ok_rule");
    await user.type(screen.getByLabelText("Name"), "OK");
    await user.click(screen.getByRole("button", { name: "Add action" }));
    await user.selectOptions(screen.getByLabelText("Add a field"), "priority");
    expect(renderTester).toHaveBeenLastCalledWith(undefined);
    await user.selectOptions(screen.getByLabelText("Priority value"), "1");

    expect(renderTester).toHaveBeenLastCalledWith(expect.objectContaining({ key: "ok_rule", actions: [{ kind: "SetFields", assignments: { priority: 1 } }] }));
  });

  it("picks types and groups by name, and keeps each action's fields when actions move", async () => {
    const user = userEvent.setup();
    const onSubmit = vi.fn();
    const onTypeKeyChange = vi.fn();
    render(<RuleForm type={incident} onTypeKeyChange={onTypeKeyChange} submitting={false} serverErrors={{}} onSubmit={onSubmit} />);
    await user.type(screen.getByLabelText("Key"), "route");
    await user.type(screen.getByLabelText("Name"), "Route");
    await user.selectOptions(screen.getByLabelText("Type"), "Work item");
    expect(onTypeKeyChange).toHaveBeenCalledWith("work_item");

    await user.click(screen.getByRole("button", { name: "Add condition" }));
    await user.selectOptions(screen.getByLabelText("Condition 1 field"), "assignmentGroupId");
    await user.selectOptions(screen.getByLabelText("Condition 1 value"), "Network team");
    await user.click(screen.getByRole("button", { name: "Add action" }));
    await user.selectOptions(screen.getByLabelText("Add a field"), "title");
    await user.type(screen.getByLabelText("Title value"), "Routed");
    await user.click(screen.getByRole("button", { name: "Add action" }));
    await user.selectOptions(screen.getByLabelText("Action 2 kind"), "Assign");
    await user.selectOptions(screen.getByLabelText("Assignment group"), "Network team");
    await user.click(screen.getByRole("button", { name: "Move action 2 up" }));
    expect(screen.getByLabelText("Title value")).toHaveValue("Routed");
    await user.click(screen.getByRole("button", { name: "Create rule" }));

    expect(onSubmit).toHaveBeenCalledWith(
      expect.objectContaining({
        typeKey: "work_item",
        condition: { "==": [{ var: "assignmentGroupId" }, group] },
        actions: [
          { kind: "Assign", assignmentGroupId: group, assigneeId: null },
          { kind: "SetFields", assignments: { title: "Routed" } },
        ],
      }),
    );
  });

  it("keeps expressions when fields to set are edited by name", async () => {
    const user = userEvent.setup();
    const onSubmit = vi.fn();
    const title = { cat: ["[URGENT] ", { var: "title" }] };
    const rule = { ...base, description: null, order: 0, actions: [{ kind: "SetFields", assignments: { title, "ext.site": "HQ" } }] } as unknown as AutomationRule;
    render(<RuleForm initial={rule} type={incident} onTypeKeyChange={vi.fn()} submitting={false} serverErrors={{}} onSubmit={onSubmit} />);
    expect(screen.getByText(JSON.stringify(title))).toBeInTheDocument();
    await user.selectOptions(screen.getByLabelText("Add a field"), "priority");
    await user.click(screen.getByRole("button", { name: "Save rule" }));
    expect(screen.getByText("Action 1: Priority needs a value. Fill it in or remove the field.")).toBeInTheDocument();
    await user.selectOptions(screen.getByLabelText("Priority value"), "1");
    await user.click(screen.getByRole("button", { name: "Save rule" }));
    expect(onSubmit).toHaveBeenCalledWith(expect.objectContaining({ actions: [{ kind: "SetFields", assignments: { title, "ext.site": "HQ", priority: 1 } }] }));
  });

  it("says which schedule condition isn't finished, and that there must be one", async () => {
    const user = userEvent.setup();
    const onSubmit = vi.fn();
    render(<RuleForm type={incident} onTypeKeyChange={vi.fn()} submitting={false} serverErrors={{}} onSubmit={onSubmit} />);
    await user.type(screen.getByLabelText("Key"), "nudge");
    await user.type(screen.getByLabelText("Name"), "Nudge");
    await user.click(screen.getByLabelText("On a schedule"));
    await user.click(screen.getByRole("button", { name: "Remove condition 2" }));
    await user.click(screen.getByRole("button", { name: "Remove condition 1" }));
    await user.click(screen.getByRole("button", { name: "Create rule" }));
    expect(screen.getByRole("alert")).toHaveTextContent("Items to act on: add at least one condition.");
    await user.click(screen.getByRole("button", { name: "Add condition" }));
    expect(screen.getByRole("alert")).toHaveTextContent("State needs a value");
    expect(onSubmit).not.toHaveBeenCalled();
  });
});
