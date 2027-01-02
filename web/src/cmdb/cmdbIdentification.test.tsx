import * as confirms from "@/components/ui/confirm";
import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { checkIdentificationRules } from "@/cmdb/cmdbModel";
import { CmdbIdentificationPage } from "@/routes/CmdbIdentificationPage";
import { renderWithRouter } from "@/test/renderWithRouter";

const state = vi.hoisted(() => ({
  permissions: ["cmdb.read", "cmdb.manage"] as string[],
  rules: { typeKey: "laptop", declaredOn: "computer", rules: [["serial"]], updatedAt: null } as { typeKey: string; declaredOn: string | null; rules: string[][]; updatedAt: null },
  etag: undefined as string | undefined,
  save: vi.fn(),
  remove: vi.fn(),
}));

vi.mock("@/api/queries", () => ({
  useMe: () => ({ data: { permissions: state.permissions.map((permission) => ({ permission, scopes: ["All"] })) } }),
  useTypes: () => ({ data: [{ key: "laptop", name: "Laptop", family: "ConfigurationItem", isAbstract: false }, { key: "incident", name: "Incident", family: "WorkItem", isAbstract: false }] }),
  useType: () => ({ data: { key: "laptop", fields: [{ key: "serial", label: "Serial number", type: "Text" }, { key: "mac", label: "MAC address", type: "Text" }, { key: "managed", label: "Managed", type: "Boolean" }] } }),
  useIdentificationRules: () => ({ isError: false, data: { rules: state.rules, etag: state.etag } }),
  useDeclaredIdentificationRules: () => ({ isError: false, data: [{ typeKey: "laptop" }, { typeKey: "gone" }] }),
  useSetIdentificationRules: () => ({ mutate: state.save, isPending: false, error: null }),
  useDeleteIdentificationRules: () => ({ mutate: state.remove, isPending: false, error: null }),
}));

describe("identification rules", () => {
  beforeEach(() => {
    state.permissions = ["cmdb.read", "cmdb.manage"];
    state.rules = { typeKey: "laptop", declaredOn: "computer", rules: [["serial"]], updatedAt: null };
    state.etag = undefined;
    state.save.mockReset();
    state.remove.mockReset();
  });

  it("checks rules like the server does", () => {
    expect(checkIdentificationRules([["serial"], ["mac", "name"]])).toBeNull();
    expect(checkIdentificationRules([[]])).toMatch(/1-3 fields/);
    expect(checkIdentificationRules([["serial", "serial"]])).toMatch(/twice/);
    expect(checkIdentificationRules([["mac", "name"], ["name", "mac"]])).toMatch(/repeats/);
    expect(checkIdentificationRules(Array.from({ length: 6 }, (_, i) => [`f${i}`]))).toMatch(/at most 5/);
  });

  it("lists the types with rules of their own", async () => {
    await renderWithRouter(<CmdbIdentificationPage />);
    const group = await screen.findByRole("group", { name: "Types with their own rules" });
    expect(within(group).getByRole("button", { name: "Laptop" })).toHaveAttribute("aria-pressed", "true");
    await userEvent.click(within(group).getByRole("button", { name: "gone" }));
    expect(within(group).getByRole("button", { name: "gone" })).toHaveAttribute("aria-pressed", "true");
  });

  it("gives a type its own rules instead of inherited ones, without an ETag", async () => {
    await renderWithRouter(<CmdbIdentificationPage />);
    expect(await screen.findByText("Inherited from computer")).toBeInTheDocument();
    expect(screen.getByRole("option", { name: "Laptop" })).toBeInTheDocument();
    expect(screen.queryByRole("option", { name: "Incident" })).not.toBeInTheDocument();

    await userEvent.click(screen.getByRole("button", { name: "Add rule" }));
    // Fields that can't single out an item aren't offered.
    expect(screen.queryByRole("option", { name: "Managed" })).not.toBeInTheDocument();
    await userEvent.selectOptions(screen.getByLabelText("Rule 2 field 1"), "mac");
    await userEvent.selectOptions(screen.getByLabelText("Rule 2 field 2"), "name");
    await userEvent.click(screen.getByRole("button", { name: "Move rule 2 up" }));
    await userEvent.click(screen.getByRole("button", { name: "Save rules" }));
    expect(state.save).toHaveBeenCalledWith({ etag: undefined, rules: [["mac", "name"], ["serial"]] });
    expect(screen.queryByRole("button", { name: "Use inherited rules" })).not.toBeInTheDocument();
  });

  it("replaces its own rules with the ETag and refuses a bad rule before saving", async () => {
    state.rules = { ...state.rules, declaredOn: "laptop" };
    state.etag = '"7"';
    vi.spyOn(confirms, "confirmAction").mockResolvedValue(true);
    await renderWithRouter(<CmdbIdentificationPage />);
    await userEvent.click(await screen.findByRole("button", { name: "Add rule" }));
    await userEvent.click(screen.getByRole("button", { name: "Save rules" }));
    expect(state.save).not.toHaveBeenCalled();
    expect(screen.getByRole("alert")).toHaveTextContent("Rule 2 needs 1-3 fields.");

    await userEvent.selectOptions(screen.getByLabelText("Rule 2 field 1"), "mac");
    await userEvent.click(screen.getByRole("button", { name: "Save rules" }));
    expect(state.save).toHaveBeenCalledWith({ etag: '"7"', rules: [["serial"], ["mac"]] });
    await userEvent.click(screen.getByRole("button", { name: "Use inherited rules" }));
    expect(state.remove).toHaveBeenCalledWith('"7"');
  });

  it("only shows rules to readers", async () => {
    state.permissions = ["cmdb.read"];
    await renderWithRouter(<CmdbIdentificationPage />);
    expect(await screen.findByText("Serial number")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Save rules" })).not.toBeInTheDocument();
  });
});
