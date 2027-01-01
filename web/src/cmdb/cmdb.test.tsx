import { fireEvent, render, screen } from "@testing-library/react";
import type { ConfigurationItem } from "@/api/queries";
import type { Field, Rule } from "@/forms/formRules";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { renderWithRouter } from "@/test/renderWithRouter";
import { CiForm } from "./CiForm";
import { extensionDisplay } from "@/forms/extensionDisplay";
import { canManageCmdb, canReadCmdb, extensionValues, relationshipKinds, relationshipText } from "./cmdbModel";
import { WorkItemCis } from "./WorkItemCis";

const mutate = vi.fn();
const linked = [{ id: "ci-1", typeKey: "server", name: "<b>web-01</b>", status: "Retired", updatedAt: "2026-12-01T00:00:00Z", lastSeenAt: null }];

const field = (overrides: Partial<Field> & Pick<Field, "key" | "label" | "type">): Field => ({
  description: null,
  declaredOn: "server",
  isRequired: false,
  requiredWhen: null,
  options: [],
  referenceTypeKey: null,
  maxLength: null,
  isIndexed: false,
  listKey: null,
  choices: [],
  ...overrides,
});

const serverFields: Field[] = [
  field({ key: "rack", label: "Rack", type: "Text", isRequired: true }),
  field({
    key: "tier",
    label: "Tier",
    type: "Choice",
    options: ["gold", "silver"],
    choices: [
      { key: "gold", label: "Gold", isActive: true },
      { key: "silver", label: "Silver", isActive: true },
    ],
  }),
  field({ key: "decommission_notes", label: "Decommission notes", type: "LongText" }),
];

// Decommission notes show only for retired servers.
const serverRules: Rule[] = [
  {
    ruleKey: "notes_when_retired",
    declaredOn: "server",
    kind: "Visible",
    condition: { "==": [{ var: "status" }, "Retired"] },
    message: null,
    fieldKey: "decommission_notes",
    priority: 0,
    value: null,
    assignments: null,
    allowedOptions: [],
  },
];

const typesByKey: Record<string, { fields: Field[]; rules: Rule[] }> = { server: { fields: serverFields, rules: serverRules }, application: { fields: [], rules: [] } };

vi.mock("@/api/queries", () => ({
  useType: (key: string) => ({ isPending: false, isError: false, data: typesByKey[key] && { key, ...typesByKey[key] } }),
  useWorkItemConfigurationItems: () => ({ isPending: false, isError: false, data: linked }),
  useLinkConfigurationItem: () => ({ mutate, isPending: false, isError: false, error: null }),
  useConfigurationItems: () => ({ isPending: false, isError: false, data: { pages: [{ items: [] }] } }),
}));

const me = (...permissions: string[]) => ({ permissions: permissions.map((permission) => ({ permission })) });

describe("cmdb permissions and wording", () => {
  it("reads and manages only with the matching permission", () => {
    expect(canReadCmdb(me("cmdb.read"))).toBe(true);
    expect(canManageCmdb(me("cmdb.read"))).toBe(false);
    expect(canManageCmdb(me("cmdb.manage"))).toBe(true);
    expect(canReadCmdb(undefined)).toBe(false);
  });

  it("phrases every kind from both ends and shows unknown kinds as they are", () => {
    expect(relationshipText("RunsOn", "Outgoing", "web-01")).toBe("runs on web-01");
    expect(relationshipText("RunsOn", "Incoming", "web-01")).toBe("runs web-01");
    expect(relationshipText("HostedOn", "Incoming", "web-01")).toBe("hosts web-01");
    for (const kind of relationshipKinds) {
      expect(relationshipText(kind, "Outgoing", "web-01")).not.toContain(kind);
      expect(relationshipText(kind, "Incoming", "web-01")).not.toMatch(/incoming/);
    }
    expect(relationshipText("Mirrors", "Outgoing", "web-01")).toBe("Mirrors web-01");
    expect(relationshipText("Mirrors", "Incoming", "web-01")).toBe("(Mirrors, incoming) web-01");
  });
});

describe("WorkItemCis", () => {
  beforeEach(() => mutate.mockReset());

  it("lists linked items as text and lets editors remove them", async () => {
    renderWithRouter(<WorkItemCis workItemId="w-1" canEdit />);
    const link = await screen.findByRole("link", { name: "<b>web-01</b>" });
    expect(link).toHaveAttribute("href", "/cmdb/ci-1");
    expect(document.querySelector("b")).toBeNull();
    expect(screen.getByText(/server, Retired/)).toBeInTheDocument();

    fireEvent.click(screen.getByRole("button", { name: "Remove" }));
    expect(mutate).toHaveBeenCalledWith({ itemId: "ci-1", link: false });
  });

  it("hides changes from people who can't edit the work item", async () => {
    renderWithRouter(<WorkItemCis workItemId="w-1" canEdit={false} />);
    await screen.findByRole("link", { name: "<b>web-01</b>" });
    expect(screen.queryByRole("button", { name: "Remove" })).toBeNull();
    expect(screen.queryByRole("button", { name: "Add" })).toBeNull();
  });
});

describe("extension values", () => {
  it("leaves out empty values and keeps what hidden fields had saved", () => {
    expect(extensionValues({ rack: "A1", tier: "", notes: "typed", gone: null }, new Set(["notes", "kept"]), { notes: "saved", kept: 3 })).toEqual({ rack: "A1", notes: "saved", kept: 3 });
    expect(extensionValues({ rack: "A1" }, new Set(["notes"]), null)).toEqual({ rack: "A1" });
  });

  it("labels values by field, in field order, with unknown fields last", () => {
    expect(extensionDisplay(serverFields, { zone: "eu", tier: "gold", rack: "A1", flag: true, empty: "" })).toEqual([
      { key: "rack", label: "Rack", text: "A1" },
      { key: "tier", label: "Tier", text: "Gold" },
      { key: "flag", label: "flag", text: "Yes" },
      { key: "zone", label: "zone", text: "eu" },
    ]);
  });
  it("marks person values so they can be shown by name, and shows dates as the calendar date", () => {
    const fields = [
      field({ key: "business_owner", label: "Business owner", type: "Person" }),
      field({ key: "warranty_expires_on", label: "Warranty expires", type: "Date" }),
    ];

    const shown = extensionDisplay(fields, { business_owner: "0194f3c0-0000-7000-8000-000000000001", warranty_expires_on: "2027-01-31" });

    expect(shown[0]).toEqual({
      key: "business_owner",
      label: "Business owner",
      text: "0194f3c0-0000-7000-8000-000000000001",
      personId: "0194f3c0-0000-7000-8000-000000000001",
    });
    expect(shown[1]?.text).toBe(new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeZone: "UTC" }).format(Date.UTC(2027, 0, 31)));
  });
});

const saved: ConfigurationItem = {
  id: "ci-1",
  typeKey: "server",
  coreTypeKey: "server",
  name: "web-01",
  description: null,
  status: "Retired",
  ownerGroup: null,
  externalSource: null,
  externalId: null,
  ext: { rack: "A1", decommission_notes: "Moved to the new hall" },
  createdAt: "2026-12-01T00:00:00Z",
  updatedAt: "2026-12-01T00:00:00Z",
  lastSeenAt: null,
  missingSince: null,
  sources: [],
  fieldSources: {},
};

describe("CiForm", () => {
  it("requires a name and submits the chosen type", () => {
    const onSubmit = vi.fn();
    render(<CiForm types={[{ key: "server", name: "Server" }, { key: "application", name: "Application" }]} submitting={false} serverErrors={{}} onSubmit={onSubmit} />);
    fireEvent.click(screen.getByRole("button", { name: "Save" }));
    expect(onSubmit).not.toHaveBeenCalled();
    expect(screen.getByText("A name is required.")).toBeInTheDocument();

    fireEvent.change(screen.getByLabelText("Type"), { target: { value: "application" } });
    fireEvent.change(screen.getByLabelText("Name"), { target: { value: " Billing " } });
    fireEvent.click(screen.getByRole("button", { name: "Save" }));
    expect(onSubmit).toHaveBeenCalledWith({ typeKey: "application", name: "Billing", description: null, status: "Active", ext: {} });
  });

  it("edits extension fields, checking the type's rules before saving", () => {
    const onSubmit = vi.fn();
    render(<CiForm types={[{ key: "server", name: "Server" }]} submitting={false} serverErrors={{}} onSubmit={onSubmit} />);
    fireEvent.change(screen.getByLabelText("Name"), { target: { value: "db-01" } });
    expect(screen.queryByLabelText("Decommission notes")).toBeNull();

    fireEvent.click(screen.getByRole("button", { name: "Save" }));
    expect(onSubmit).not.toHaveBeenCalled();
    expect(screen.getByText(/Rack is required/)).toBeInTheDocument();

    fireEvent.change(screen.getByLabelText(/^Rack/), { target: { value: "B2" } });
    fireEvent.change(screen.getByLabelText("Tier"), { target: { value: "silver" } });
    fireEvent.click(screen.getByRole("button", { name: "Save" }));
    expect(onSubmit).toHaveBeenCalledWith(expect.objectContaining({ typeKey: "server", ext: { rack: "B2", tier: "silver" } }));
  });

  it("keeps the saved value of a field its rules hide", () => {
    const onSubmit = vi.fn();
    render(<CiForm initial={saved} types={[{ key: "server", name: "Server" }]} submitting={false} serverErrors={{}} onSubmit={onSubmit} />);
    expect(screen.getByLabelText("Decommission notes")).toHaveValue("Moved to the new hall");

    fireEvent.change(screen.getByLabelText("Status"), { target: { value: "Active" } });
    expect(screen.queryByLabelText("Decommission notes")).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: "Save" }));
    expect(onSubmit).toHaveBeenCalledWith(expect.objectContaining({ status: "Active", ext: { rack: "A1", decommission_notes: "Moved to the new hall" } }));
  });

  it("shows server errors by their field, and others together", () => {
    render(<CiForm types={[{ key: "server", name: "Server" }]} submitting={false} serverErrors={{ "ext.rack": "Rack is taken.", "ext.legacy": "Unknown field." }} onSubmit={vi.fn()} />);
    expect(screen.getByText("Rack is taken.")).toBeInTheDocument();
    expect(screen.getByRole("alert")).toHaveTextContent("ext.legacy: Unknown field.");
  });
});
