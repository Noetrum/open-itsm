import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { ResolvedType } from "@/api/client";
import type { TypeSummary, ValueList } from "@/api/configuration";
import { TypePage } from "@/routes/TypePage";
import { renderWithRouter } from "@/test/renderWithRouter";
import { TypeForm } from "./TypeForm";
import { ValueListForm } from "./ValueListForm";

const summary = (key: string, name: string, parentKey: string | null, isCore = true): TypeSummary => ({ key, name, parentKey, isCore, family: "WorkItem", description: null, isAbstract: parentKey === null });
const types = [summary("work_item", "Work item", null), summary("incident", "Incident", "work_item"), summary("outage", "Outage", "incident", false)];
const outage: ResolvedType = {
  key: "outage", name: "Outage", description: null, family: "WorkItem", parentKey: "incident", isAbstract: false, isCore: false, lineage: ["work_item", "incident", "outage"],
  fields: [
    { key: "site", label: "Site", description: "Where it is", type: "Choice", declaredOn: "incident", isRequired: false, requiredWhen: null, options: [], referenceTypeKey: null, maxLength: null, isIndexed: false, listKey: "sites", choices: [] },
    { key: "users", label: "Users affected", description: null, type: "WholeNumber", declaredOn: "outage", isRequired: true, requiredWhen: null, options: [], referenceTypeKey: null, maxLength: null, isIndexed: false, listKey: null, choices: [] },
  ],
  rules: [], warnings: [{ code: "hidden_required_field", message: "'Users affected' is required but can be hidden.", fieldKey: "users", ruleKey: "r" }], lifecycle: null, coreFields: [],
};

const saved = { ...outage.fields[1], typeKey: "outage", type: "Choice", options: ["a", "b"], isRequired: true, sortOrder: 3 };
const state = vi.hoisted(() => ({ addField: vi.fn(), updateField: vi.fn(), updateType: vi.fn(), permissions: ["metadata.manage"] }));
vi.mock("@/api/queries", () => ({
  useType: () => ({ isPending: false, isError: false, data: outage }),
  useTypes: () => ({ isPending: false, isError: false, data: types }),
  useGroups: () => ({ data: [] }),
  useMe: () => ({ data: { permissions: state.permissions.map((permission) => ({ permission, scopes: [] })) } }),
}));
vi.mock("@/api/catalog", () => ({ useValueLists: () => ({ data: [{ key: "sites", name: "Sites" }] }) }));
vi.mock("./LifecycleSection", () => ({ LifecycleSection: () => null }));
vi.mock("./RulesSection", () => ({ RulesSection: () => null }));
vi.mock("@/api/configuration", () => ({
  useAddField: () => ({ mutate: state.addField, reset: vi.fn(), isPending: false, error: null }),
  useField: () => ({ isPending: false, isError: false, data: { field: saved, etag: '"4"' } }),
  useUpdateField: () => ({ mutate: state.updateField, isPending: false, error: null }),
  useTypeDefinition: () => ({ isPending: false, isError: false, data: { type: { key: "outage", parentKey: "incident", name: "Outage", description: null, isAbstract: false }, etag: '"5"' } }),
  useUpdateType: () => ({ mutate: state.updateType, isPending: false, error: null }),
  useCreateType: () => ({ mutate: vi.fn(), isPending: false, error: null }),
}));

beforeEach(() => {
  state.permissions = ["metadata.manage"];
  state.addField.mockReset();
  state.updateField.mockReset();
  state.updateType.mockReset();
});

const list = (change: Partial<ValueList> = {}): ValueList => ({
  key: "sites", name: "Sites", description: null, isCore: false, usedBy: [], parentListKey: null,
  values: [
    { key: "hq", label: "Head office", sortOrder: 10, isActive: true, stateCategory: null, parentKey: null },
    { key: "depot", label: "Depot", sortOrder: 20, isActive: true, stateCategory: null, parentKey: null },
  ],
  ...change,
});

describe("ValueListForm", () => {
  it("relabels, retires, reorders and adds values, but offers no way to remove or rekey a saved one", async () => {
    const user = userEvent.setup();
    const onSubmit = vi.fn();
    render(<ValueListForm existing={list()} submitting={false} serverErrors={{}} onSubmit={onSubmit} />);
    expect(screen.queryByRole("button", { name: "Remove value 1" })).not.toBeInTheDocument();
    expect(screen.queryByRole("textbox", { name: "Value 1 key" })).not.toBeInTheDocument();
    await user.clear(screen.getByRole("textbox", { name: "Value 1 label" }));
    await user.type(screen.getByRole("textbox", { name: "Value 1 label" }), "HQ");
    await user.click(screen.getByRole("checkbox", { name: "Value 2 active" }));
    await user.click(screen.getByRole("button", { name: "Move value 2 up" }));
    await user.click(screen.getByRole("button", { name: "Add value" }));
    await user.type(screen.getByRole("textbox", { name: "Value 3 label" }), "Lab 2");
    await user.click(screen.getByRole("button", { name: "Save list" }));
    expect(onSubmit).toHaveBeenCalledWith("sites", expect.objectContaining({
      items: [expect.objectContaining({ key: "depot", isActive: false }), expect.objectContaining({ key: "hq", label: "HQ" }), expect.objectContaining({ key: "lab_2", label: "Lab 2" })],
    }));
  });

  it("puts each mistake next to its value and doesn't send the list", async () => {
    const user = userEvent.setup();
    const onSubmit = vi.fn();
    render(<ValueListForm submitting={false} serverErrors={{}} onSubmit={onSubmit} />);
    await user.click(screen.getByRole("button", { name: "Create list" }));
    expect(screen.getByRole("textbox", { name: "Value 1 label" })).toHaveAccessibleDescription("Enter a label.");
    expect(onSubmit).not.toHaveBeenCalled();
  });

  it("keeps the state of statuses a lifecycle uses, and lets new ones choose", async () => {
    const user = userEvent.setup();
    const values = [{ key: "open", label: "Open", sortOrder: 10, isActive: true, stateCategory: "New" as const, parentKey: null }];
    render(<ValueListForm existing={list({ usedBy: ["lifecycle of outage"], values })} submitting={false} serverErrors={{}} onSubmit={vi.fn()} />);
    expect(screen.getByRole("combobox", { name: "Value 1 state" })).toBeDisabled();
    expect(screen.getByRole("checkbox", { name: /These values are statuses/ })).toBeDisabled();
    await user.click(screen.getByRole("button", { name: "Add value" }));
    expect(screen.getByRole("combobox", { name: "Value 2 state" })).toBeEnabled();
  });

  it("chooses which value of the parent list each value belongs to", async () => {
    const user = userEvent.setup();
    const onSubmit = vi.fn();
    render(<ValueListForm existing={list()} parent={list({ key: "regions", values: [{ key: "north", label: "North", sortOrder: 1, isActive: true, stateCategory: null, parentKey: null }] })} submitting={false} serverErrors={{}} onSubmit={onSubmit} />);
    await user.selectOptions(screen.getByRole("combobox", { name: "Value 1 belongs to" }), "North");
    await user.click(screen.getByRole("button", { name: "Save list" }));
    expect(onSubmit).toHaveBeenCalledWith("sites", expect.objectContaining({ items: [expect.objectContaining({ parentKey: "north" }), expect.objectContaining({ parentKey: null })] }));
  });
});

describe("translations of a list's values", () => {
  it("are written one language at a time, and sent with the list", async () => {
    const user = userEvent.setup();
    const onSubmit = vi.fn();
    const values = list().values.map((v) => (v.key === "hq" ? { ...v, translations: { de: "Zentrale", fr: "Siège" } } : v));
    render(<ValueListForm existing={list({ values })} submitting={false} serverErrors={{}} onSubmit={onSubmit} />);
    const language = screen.getByRole("combobox", { name: "Language" });
    expect(within(language).getAllByRole("option").map((o) => o.textContent)).toEqual(["English (0 of 2)", "Español (0 of 2)", "Deutsch (1 of 2)", "Français (1 of 2)"]);
    expect(language).toHaveValue("de");
    expect(screen.getByRole("textbox", { name: "Head office" })).toHaveValue("Zentrale");
    await user.type(screen.getByRole("textbox", { name: "Depot" }), "Lager");
    await user.selectOptions(language, "fr");
    expect(screen.getByRole("textbox", { name: "Depot" })).toHaveValue("");
    await user.clear(screen.getByRole("textbox", { name: "Head office" }));
    await user.click(screen.getByRole("button", { name: "Save list" }));
    expect(onSubmit).toHaveBeenCalledWith("sites", expect.objectContaining({
      items: [expect.objectContaining({ key: "hq", translations: { de: "Zentrale" } }), expect.objectContaining({ key: "depot", translations: { de: "Lager" } })],
    }));
  });

  it("aren't offered for statuses, and the server's objections to them show", () => {
    const { rerender } = render(<ValueListForm existing={list()} submitting={false} serverErrors={{ "items[0].translations": "Too long." }} onSubmit={vi.fn()} />);
    expect(screen.getByRole("alert")).toHaveTextContent("Too long.");
    rerender(<ValueListForm key="statuses" existing={list({ values: list().values.map((v) => ({ ...v, stateCategory: "New" as const })) })} submitting={false} serverErrors={{}} onSubmit={vi.fn()} />);
    expect(screen.queryByRole("group", { name: "Translations" })).not.toBeInTheDocument();
  });
});

describe("TypeForm", () => {
  it("makes the key from the name and starts from the type it was opened for", async () => {
    const user = userEvent.setup();
    const onSubmit = vi.fn();
    render(<TypeForm types={types} parentKey="incident" submitting={false} serverErrors={{}} onSubmit={onSubmit} />);
    await user.type(screen.getByRole("textbox", { name: /^Name/ }), "Security incident");
    await user.click(screen.getByRole("button", { name: "Create type" }));
    expect(onSubmit).toHaveBeenCalledWith({ key: "security_incident", name: "Security incident", parentKey: "incident", description: null, isAbstract: false });
  });
});

describe("TypePage", () => {
  it("shows where each field comes from, links to its list, and passes on the server's advice", async () => {
    renderWithRouter(<TypePage typeKey="outage" />);
    const fields = await screen.findByRole("table", { name: "Fields" });
    expect(within(fields).getByRole("link", { name: "Incident" })).toHaveAttribute("href", "/types/incident");
    expect(within(fields).getByRole("link", { name: "sites" })).toHaveAttribute("href", "/lists/sites");
    expect(within(fields).getByText("This type")).toBeInTheDocument();
    expect(screen.getByText("'Users affected' is required but can be hidden.")).toBeInTheDocument();
  });

  it("adds a choice field that takes its options from a list", async () => {
    const user = userEvent.setup();
    renderWithRouter(<TypePage typeKey="outage" />);
    await user.click(await screen.findByRole("button", { name: "Add field" }));
    const form = within(screen.getByRole("form", { name: "New field" }));
    await user.type(form.getByRole("textbox", { name: /^Label/ }), "Second site");
    await user.selectOptions(form.getByRole("combobox", { name: /^Holds/ }), "One choice");
    await user.selectOptions(form.getByRole("combobox", { name: "Options from" }), "List: Sites");
    await user.click(form.getByRole("radio", { name: "Always required" }));
    await user.click(form.getByRole("button", { name: "Add field" }));
    expect(state.addField).toHaveBeenCalledWith(expect.objectContaining({ key: "second_site", type: "Choice", listKey: "sites", isRequired: true }), expect.anything());
  });

  it("changes the type's own field with its ETag, but not what it holds or an option in use", async () => {
    const user = userEvent.setup();
    renderWithRouter(<TypePage typeKey="outage" />);
    expect(await screen.findByRole("button", { name: "Edit Users affected" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Edit Site" })).not.toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Edit Users affected" }));
    const form = within(screen.getByRole("form", { name: "Edit field" }));
    expect(form.getByRole("textbox", { name: /^Key/ })).toBeDisabled();
    expect(form.getByRole("combobox", { name: /^Holds/ })).toBeDisabled();
    const options = form.getByRole("textbox", { name: /^Options, one per line/ });
    await user.clear(options);
    await user.type(options, "b");
    await user.click(form.getByRole("button", { name: "Save field" }));
    expect(options).toHaveAccessibleDescription(/keep them: a/);
    expect(state.updateField).not.toHaveBeenCalled();
    await user.type(options, "{enter}c{enter}a");
    await user.click(form.getByRole("button", { name: "Save field" }));
    expect(state.updateField).toHaveBeenCalledWith({ field: expect.objectContaining({ key: "users", options: ["b", "c", "a"], isRequired: true, sortOrder: 3 }) as unknown, etag: '"4"' }, expect.anything());
  });

  it("translates the type's own field and its options", async () => {
    const user = userEvent.setup();
    renderWithRouter(<TypePage typeKey="outage" />);
    await user.click(await screen.findByRole("button", { name: "Edit Users affected" }));
    await user.selectOptions(screen.getByRole("combobox", { name: "Language" }), "fr");
    await user.type(screen.getByRole("textbox", { name: "Translated label" }), "Utilisateurs touchés");
    await user.type(screen.getByRole("textbox", { name: "Option: b" }), "bé");
    expect(screen.queryByRole("textbox", { name: "Translated help text" })).not.toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Save field" }));
    const [{ field }] = state.updateField.mock.calls[0] as [{ field: { translations: unknown } }];
    expect(field.translations).toEqual({ fr: { label: "Utilisateurs touchés", options: { b: "bé" } } });
  });

  it("renames the type", async () => {
    const user = userEvent.setup();
    renderWithRouter(<TypePage typeKey="outage" />);
    await user.click(await screen.findByRole("button", { name: "Edit" }));
    await user.clear(screen.getByRole("textbox", { name: /^Name/ }));
    await user.type(screen.getByRole("textbox", { name: /^Name/ }), "Major outage");
    await user.click(screen.getByRole("button", { name: "Save type" }));
    expect(state.updateType).toHaveBeenCalledWith({ request: { name: "Major outage", description: null, isAbstract: false }, etag: '"5"' }, expect.anything());
  });

  it("offers no changes to people who only manage rules", async () => {
    state.permissions = ["rules.manage"];
    renderWithRouter(<TypePage typeKey="outage" />);
    expect(await screen.findByRole("table", { name: "Fields" })).toBeInTheDocument();
    expect(screen.queryByRole("button")).not.toBeInTheDocument();
    expect(screen.queryByRole("link", { name: "Derive a type" })).not.toBeInTheDocument();
  });
});
