import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { ResolvedType, WorkItem } from "@/api/client";
import type { Field, Rule } from "@/forms/formRules";
import { ApiError } from "@/api/client";
import type { TimelineEntry } from "@/api/queries";
import { toCreateRequest } from "@/forms/formRules";
import { MetadataForm } from "@/forms/MetadataForm";
import { coreChoices, createFormFields, orderErrors, withPortalChannel, displayItil, itilPatch, itilValuesOf, missingToResolve, statusOptions, withValue, type CoreField } from "./itilModel";
import { Timeline } from "./Timeline";
import { WorkItemEditor } from "./WorkItemEditor";

const mutate = vi.fn();
let updateError: unknown = null;

vi.mock("@/api/queries", () => ({
  useGroups: () => ({ isPending: false, isError: false, data: [{ id: "g-1", key: "desk", name: "Service desk" }, { id: "g-2", key: "net", name: "Network" }] }),
  useGroup: (id: string | null) => ({
    isPending: false,
    isError: false,
    data: id === "g-1" ? { id, members: [{ personId: "a-1", displayName: "Nina Agent" }] } : id === "g-2" ? { id, members: [{ personId: "a-2", displayName: "Ned Network" }] } : undefined,
  }),
  useUpdateWorkItem: () => ({ mutate, isPending: false, error: updateError }),
  usePeopleSearch: (search: string) => ({
    isPending: false,
    isError: false,
    data: search === "" ? undefined : [
      { id: "p-1", displayName: "Rae Requester", email: "r@example.test", isActive: true, kind: "Person" },
      { id: "p-2", displayName: "Gone Person", email: "g@example.test", isActive: false, kind: "Person" },
    ],
  }),
}));

const field = (f: Partial<CoreField> & Pick<CoreField, "path" | "label" | "kind">): CoreField => ({
  listKey: null, parentPath: null, levels: [], maxLength: null, requiredToResolve: false, choices: [], notBeforePath: null, ...f,
});

const category = field({
  path: "category", label: "Category", kind: "Choice", listKey: "incident_category",
  choices: [
    { key: "hardware", label: "Hardware", isActive: true, parentKey: null },
    { key: "network", label: "Network", isActive: true, parentKey: null },
    { key: "legacy", label: "Legacy", isActive: false, parentKey: null },
  ],
});
const subcategory = field({
  path: "subcategory", label: "Subcategory", kind: "Choice", parentPath: "category",
  choices: [
    { key: "laptop", label: "Laptop", isActive: true, parentKey: "hardware" },
    { key: "printer", label: "Printer", isActive: true, parentKey: "hardware" },
    { key: "wifi", label: "Wi-Fi", isActive: true, parentKey: "network" },
  ],
});
const impact = field({ path: "impact", label: "Impact", kind: "Level", levels: [{ value: 1, label: "High" }, { value: 2, label: "Medium" }, { value: 3, label: "Low" }] });
const major = field({ path: "majorIncident", label: "Major incident", kind: "Boolean" });
const requestedFor = field({ path: "requestedForId", label: "Requested for", kind: "Person" });
const resolutionCode = field({
  path: "resolutionCode", label: "Resolution code", kind: "Choice", requiredToResolve: true,
  choices: [{ key: "fixed", label: "Fixed", isActive: true, parentKey: null }],
});
const resolutionNotes = field({ path: "resolutionNotes", label: "Resolution notes", kind: "LongText", maxLength: 4000 });
const all = [category, subcategory, impact, major, requestedFor, resolutionCode, resolutionNotes];

const emptyItil = {
  category: null, subcategory: null, channel: null, severity: null, impact: null, urgency: null, majorIncident: null,
  resolutionCode: null, resolutionNotes: null, requestedFor: null, dueAt: null, rootCause: null, workaround: null, knownError: null,
  changeType: null, risk: null, plannedStartAt: null, plannedEndAt: null, implementationPlan: null, backoutPlan: null, testPlan: null, businessJustification: null,
};

const item: WorkItem = {
  id: "w-1", number: "INC000001", typeKey: "incident", coreTypeKey: "incident", title: "Printer jam", description: null,
  status: "in_progress", statusLabel: "In progress", stateCategory: "Active", priority: 3,
  requester: { id: "p-9", displayName: "Rae" }, createdBy: { id: "p-9", displayName: "Rae" },
  assignmentGroup: null, assignee: null, createdAt: "2026-12-01T10:00:00Z", updatedAt: "2026-12-01T10:00:00Z",
  resolvedAt: null, closedAt: null, ext: {},
  itil: { ...emptyItil, category: "hardware", subcategory: "printer", impact: 2 },
};

const status = (key: string, label: string, stateCategory: string) => ({ key, label, isActive: true, parentKey: null, sortOrder: 0, stateCategory });
const type = {
  key: "incident", name: "Incident", coreFields: all, fields: [], rules: [],
  lifecycle: {
    declaredOn: "incident", isCore: true, statusListKey: "incident_status", initialStatus: "new",
    statuses: [status("new", "New", "New"), status("in_progress", "In progress", "Active"), status("resolved", "Resolved", "Resolved")],
    transitions: { new: ["in_progress"], in_progress: ["resolved", "new"] },
  },
} as unknown as ResolvedType; // Only the members the editor reads.

describe("itil model", () => {
  it("offers only active children of the selected parent, keeping a held inactive value", () => {
    expect(coreChoices(subcategory, { category: "hardware" }).map((c) => c.key)).toEqual(["laptop", "printer"]);
    expect(coreChoices(subcategory, { category: null })).toEqual([]);
    expect(coreChoices(category, { category: "legacy" }).map((c) => c.key)).toEqual(["hardware", "network", "legacy"]);
    expect(coreChoices(category, { category: "gone" }).at(-1)).toEqual({ key: "gone", label: "gone" });
  });

  it("clears a child that doesn't belong to the new parent", () => {
    expect(withValue(all, { category: "hardware", subcategory: "printer" }, "category", "network")).toMatchObject({ category: "network", subcategory: null });
    expect(withValue(all, { category: "hardware", subcategory: "printer" }, "category", "hardware")).toMatchObject({ subcategory: "printer" });
    expect(withValue(all, { category: "hardware", subcategory: "printer" }, "category", "")).toMatchObject({ category: null, subcategory: null });
  });

  it("labels values and patches only what changed", () => {
    expect(displayItil(category, "hardware")).toBe("Hardware");
    expect(displayItil(impact, 1)).toBe("1 – High");
    expect(displayItil(major, false)).toBe("No");
    expect(displayItil(category, null)).toBeNull();
    expect(itilPatch(all, { category: "hardware", impact: 2, resolutionNotes: null }, { category: "hardware", impact: 1, resolutionNotes: "  " })).toEqual({ impact: 1 });
    expect(itilPatch(all, { impact: 2 }, { impact: null })).toEqual({ impact: null });
    expect(missingToResolve(all, { resolutionCode: "" }).map((f) => f.path)).toEqual(["resolutionCode"]);
  });

  it("reads requested-for as an id and picks create-form fields per audience", () => {
    expect(itilValuesOf({ ...item, itil: { ...item.itil, requestedFor: { id: "p-1", displayName: "Rae" } } }).requestedForId).toBe("p-1");
    expect(createFormFields(all, { portal: true, canReadPeople: true }).map((f) => f.path)).toEqual(["category", "subcategory"]);
    expect(createFormFields(all, { portal: false, canReadPeople: false }).map((f) => f.path)).toEqual(["category", "subcategory", "impact", "majorIncident"]);
    expect(createFormFields(all, { portal: false, canReadPeople: true }).map((f) => f.path)).toContain("requestedForId");
  });

  it("asks requesters in the portal why they need a service request", () => {
    const justification = field({ path: "businessJustification", label: "Business justification", kind: "LongText", maxLength: 4000 });
    expect(createFormFields([...all, justification], { portal: true, canReadPeople: false }).map((f) => f.path)).toContain("businessJustification");
  });

  it("refuses a planned end before the planned start", () => {
    const start = field({ path: "plannedStartAt", label: "Planned start", kind: "DateTime" });
    const end = field({ path: "plannedEndAt", label: "Planned end", kind: "DateTime", notBeforePath: "plannedStartAt" });
    expect(orderErrors([start, end], { plannedStartAt: "2027-01-09T22:00:00Z", plannedEndAt: "2027-01-09T22:30:00+01:00" })).toEqual({
      plannedEndAt: "Planned end can't be before planned start.",
    });
    expect(orderErrors([start, end], { plannedStartAt: "2027-01-09T22:00:00Z", plannedEndAt: "2027-01-09T22:00:00Z" })).toEqual({});
    expect(orderErrors([start, end], { plannedStartAt: null, plannedEndAt: "2020-01-01T00:00:00Z" })).toEqual({});
  });

  it("marks portal submissions only for types with a channel", () => {
    const channel = field({ path: "channel", label: "Channel", kind: "Choice" });
    expect(withPortalChannel([category, channel], { category: "hardware" })).toEqual({ category: "hardware", channel: "portal" });
    expect(withPortalChannel([category], { category: "hardware" })).toEqual({ category: "hardware" });
  });

  it("offers the current status and the lifecycle's moves from it", () => {
    expect(statusOptions(type, "in_progress", "In progress").map((o) => o.key)).toEqual(["in_progress", "resolved", "new"]);
    expect(statusOptions(type, "resolved", "Resolved").map((o) => o.key)).toEqual(["resolved"]);
    expect(statusOptions({ lifecycle: null }, "open", "Open")).toEqual([{ key: "open", label: "Open", stateCategory: null }]);
  });

  it("puts set ITIL values at the request root and leaves unset ones out", () => {
    const request = toCreateRequest({ typeKey: "incident", title: "x", description: "", priority: 3, ext: {} }, { category: "hardware", subcategory: null, majorIncident: false });
    expect(request).toMatchObject({ category: "hardware", majorIncident: false, typeKey: "incident" });
    expect(request).not.toHaveProperty("subcategory");
  });
});

describe("MetadataForm with ITIL fields", () => {
  it("narrows subcategories to the category and submits the values", async () => {
    const user = userEvent.setup();
    const onSubmit = vi.fn();
    render(<MetadataForm typeKey="incident" fields={[]} rules={[]} coreFields={[category, subcategory, impact]} onSubmit={onSubmit} />);

    expect(screen.getByLabelText("Subcategory")).toBeDisabled();
    await user.type(screen.getByLabelText(/Title/), "No Wi-Fi");
    await user.selectOptions(screen.getByLabelText("Category"), "network");
    expect(Array.from(screen.getByLabelText<HTMLSelectElement>("Subcategory").options, (o) => o.value)).toEqual(["", "wifi"]);
    await user.selectOptions(screen.getByLabelText("Subcategory"), "wifi");
    await user.selectOptions(screen.getByLabelText("Impact"), "1");
    await user.click(screen.getByRole("button", { name: "Create" }));

    expect(onSubmit).toHaveBeenCalledWith(expect.objectContaining({ title: "No Wi-Fi" }), { category: "network", subcategory: "wifi", impact: 1 });
  });

  it("shows server errors on built-in fields", () => {
    render(<MetadataForm typeKey="incident" fields={[]} rules={[]} coreFields={[category]} serverErrors={{ category: "Not in the list." }} onSubmit={vi.fn()} />);
    expect(screen.getByText("Not in the list.")).toBeInTheDocument();
    expect(screen.getByLabelText("Category")).toHaveAttribute("aria-invalid", "true");
  });
});

describe("WorkItemEditor", () => {
  beforeEach(() => {
    mutate.mockReset();
    updateError = null;
  });

  it("sends only changed values with the ETag it opened with", async () => {
    const user = userEvent.setup();
    render(<WorkItemEditor item={item} etag='"5"' type={type} canReadPeople onDone={vi.fn()} />);

    await user.selectOptions(screen.getByLabelText("Priority"), "2");
    await user.selectOptions(screen.getByLabelText("Category"), "network");
    await user.click(screen.getByRole("button", { name: "Save" }));

    expect(mutate).toHaveBeenCalledWith({ etag: '"5"', patch: { priority: 2, category: "network", subcategory: null } }, expect.anything());
  });

  it("edits extension fields, keeping the saved value of one the rules hide", async () => {
    const user = userEvent.setup();
    const field = (key: string, label: string, fieldType: Field["type"]): Field => ({
      key, label, type: fieldType, description: null, declaredOn: "incident", isRequired: false, requiredWhen: null,
      options: [], referenceTypeKey: null, maxLength: null, isIndexed: false, listKey: null, choices: [],
    });
    // Outage notes only show once the item is being resolved.
    const showNotes: Rule = {
      ruleKey: "notes_on_resolve", declaredOn: "incident", kind: "Visible", condition: { "==": [{ var: "stateCategory" }, "Resolved"] },
      message: null, fieldKey: "outage_notes", priority: 0, value: null, assignments: null, allowedOptions: [],
    };
    const withExt = { ...type, fields: [field("customer_ref", "Customer reference", "Text"), field("outage_notes", "Outage notes", "LongText")], rules: [showNotes] } as ResolvedType;
    render(<WorkItemEditor item={{ ...item, ext: { customer_ref: "C-1", outage_notes: "Saved notes" } }} etag='"5"' type={withExt} canReadPeople onDone={vi.fn()} />);

    expect(screen.queryByLabelText("Outage notes")).toBeNull();
    await user.clear(screen.getByLabelText("Customer reference"));
    await user.type(screen.getByLabelText("Customer reference"), "C-2");
    await user.click(screen.getByRole("button", { name: "Save" }));
    expect(mutate).toHaveBeenCalledWith({ etag: '"5"', patch: { ext: { customer_ref: "C-2" } } }, expect.anything());

    await user.selectOptions(screen.getByLabelText("Status"), "in_progress");
    await user.selectOptions(screen.getByLabelText("Status"), "resolved");
    expect(screen.getByLabelText("Outage notes")).toHaveValue("Saved notes");
  });

  it("says why a save is refused when the problem is on a field the form hides", async () => {
    const user = userEvent.setup();
    const hiddenRequired: Field = {
      key: "outage_ref", label: "Outage reference", type: "Text", description: null, declaredOn: "incident", isRequired: true, requiredWhen: null,
      options: [], referenceTypeKey: null, maxLength: null, isIndexed: false, listKey: null, choices: [],
    };
    const hide: Rule = {
      ruleKey: "never", declaredOn: "incident", kind: "Visible", condition: { "==": [1, 2] },
      message: null, fieldKey: "outage_ref", priority: 0, value: null, assignments: null, allowedOptions: [],
    };
    render(<WorkItemEditor item={item} etag='"5"' type={{ ...type, fields: [hiddenRequired], rules: [hide] } as ResolvedType} canReadPeople onDone={vi.fn()} />);
    await user.selectOptions(screen.getByLabelText("Priority"), "2");
    await user.click(screen.getByRole("button", { name: "Save" }));
    expect(mutate).not.toHaveBeenCalled();
    expect(screen.getByRole("alert")).toHaveTextContent("ext.outage_ref: Outage reference is required.");
  });

  it("needs a resolution code to resolve", async () => {
    const user = userEvent.setup();
    render(<WorkItemEditor item={item} etag='"5"' type={type} canReadPeople onDone={vi.fn()} />);

    await user.selectOptions(screen.getByLabelText("Status"), "resolved");
    expect(document.querySelector('label[for="itil-resolutionCode"]')).toHaveTextContent(/\*\(required\)$/);
    await user.click(screen.getByRole("button", { name: "Save" }));
    expect(mutate).not.toHaveBeenCalled();
    expect(screen.getByText("Resolution code is required to resolve.")).toBeInTheDocument();

    await user.selectOptions(screen.getByLabelText(/Resolution code/), "fixed");
    await user.click(screen.getByRole("button", { name: "Save" }));
    expect(mutate).toHaveBeenCalledWith({ etag: '"5"', patch: { status: "resolved", resolutionCode: "fixed" } }, expect.anything());
  });

  it("says when nothing changed and explains a stale ETag", async () => {
    const user = userEvent.setup();
    updateError = new ApiError(412, { title: "Precondition Failed" });
    render(<WorkItemEditor item={item} etag='"5"' type={type} canReadPeople onDone={vi.fn()} />);

    expect(screen.getByRole("alert")).toHaveTextContent(/Someone else changed this item/);
    await user.click(screen.getByRole("button", { name: "Save" }));
    expect(mutate).not.toHaveBeenCalled();
    expect(screen.getByText("Nothing has changed.")).toBeInTheDocument();
  });

  it("picks requested-for from active people, and leaves it out without people.read", async () => {
    const user = userEvent.setup();
    const { unmount } = render(<WorkItemEditor item={item} etag='"5"' type={type} canReadPeople onDone={vi.fn()} />);

    await user.type(screen.getByLabelText("Requested for"), "rae{Enter}");
    expect(screen.queryByText("Gone Person")).toBeNull();
    await user.click(screen.getByRole("button", { name: "Select" }));
    await user.click(screen.getByRole("button", { name: "Save" }));
    expect(mutate).toHaveBeenCalledWith({ etag: '"5"', patch: { requestedForId: "p-1" } }, expect.anything());
    unmount();

    render(<WorkItemEditor item={item} etag='"5"' type={type} canReadPeople={false} onDone={vi.fn()} />);
    expect(screen.queryByLabelText("Requested for")).toBeNull();
  });
});

describe("WorkItemEditor assignment", () => {
  beforeEach(() => mutate.mockReset());

  it("assigns a group, then a member of it, and clears the assignee when the group changes", async () => {
    const user = userEvent.setup();
    const assigned = { ...item, assignmentGroup: { id: "g-1", key: "desk", name: "Service desk" }, assignee: { id: "a-1", displayName: "Nina Agent" } };
    render(<WorkItemEditor item={assigned} etag='"5"' type={type} canReadPeople canAssign onDone={vi.fn()} />);

    expect(screen.getByLabelText("Assignee")).toHaveValue("a-1");
    await user.selectOptions(screen.getByLabelText("Assignment group"), "g-2");
    expect(screen.getByLabelText("Assignee")).toHaveValue("");
    await user.selectOptions(screen.getByLabelText("Assignee"), "a-2");
    await user.click(screen.getByRole("button", { name: "Save" }));

    expect(mutate).toHaveBeenCalledWith({ etag: '"5"', patch: { assignmentGroupId: "g-2", assigneeId: "a-2" } }, expect.anything());
  });

  it("leaves assignment out without workitems.assign", () => {
    render(<WorkItemEditor item={item} etag='"5"' type={type} canReadPeople onDone={vi.fn()} />);
    expect(screen.queryByLabelText("Assignment group")).toBeNull();
  });
});

describe("Timeline with ITIL fields", () => {
  it("labels built-in field changes and their values", () => {
    const entries: TimelineEntry[] = [
      {
        id: "1", kind: "Changed", occurredAt: "2026-12-01T11:00:00Z",
        actor: { kind: "Person", personId: "p", displayName: "Nina", automationRule: null },
        changes: [{ field: "category", old: "hardware", new: "network", oldDisplay: null, newDisplay: null, ruleKey: null }],
        note: null,
      },
    ];
    render(<Timeline entries={entries} extLabels={{}} coreFields={all} />);
    expect(screen.getByText("Category")).toBeInTheDocument();
    expect(screen.getByText("Hardware")).toBeInTheDocument();
    expect(screen.getByText("Network")).toBeInTheDocument();
  });
});
