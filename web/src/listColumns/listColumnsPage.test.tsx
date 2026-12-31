import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { ListColumnsPage } from "@/routes/ListColumnsPage";
import { renderWithRouter } from "@/test/renderWithRouter";

const state = vi.hoisted(() => ({
  defaults: { workItems: null as string[] | null, configurationItems: null as string[] | null },
  save: vi.fn<(request: unknown, options: { onSuccess: () => void }) => void>(),
}));

vi.mock("@/api/queries", () => ({
  useListColumns: () => ({ isPending: false, isError: false, data: { workItems: ["number"], configurationItems: null, defaults: state.defaults } }),
  useChooseDefaultListColumns: () => ({ mutate: state.save, isPending: false, error: null }),
  useTypes: () => ({ data: [{ key: "incident", family: "WorkItem" }, { key: "server", family: "ConfigurationItem" }] }),
  useTypesByKey: (keys: string[]) => keys.map((key) => ({ key, coreFields: [], fields: [{ key: `${key}_field`, label: `Field of ${key}`, type: "Text", choices: [] }] })),
}));

const card = (name: string) => within(screen.getByRole("group", { name }));
const open = async () => {
  await renderWithRouter(<ListColumnsPage />);
  await screen.findByRole("heading", { name: "Work items" });
};
const shown = (name: string) =>
  card(name)
    .getAllByRole("listitem")
    .map((item) => item.textContent);

describe("ListColumnsPage", () => {
  beforeEach(() => {
    state.save.mockReset().mockImplementation((_request, options) => options.onSuccess());
    state.defaults = { workItems: null, configurationItems: null };
  });

  it("starts from the standard columns, not the administrator's own, and saves changes for everyone", async () => {
    const user = userEvent.setup();
    await open();
    expect(shown("Work items")).toEqual(["Number", "Title", "Type", "Status", "Priority", "SLA", "Group", "Assignee", "Updated"]);
    expect(shown("Configuration items")).toEqual(["Name", "Type", "Status", "Updated", "Last synced"]);

    const items = card("Configuration items");
    expect(items.getByRole("button", { name: "Save for everyone" })).toBeDisabled();
    expect(items.queryByRole("option", { name: "Field of incident" })).not.toBeInTheDocument();
    await user.selectOptions(items.getByLabelText("Add a column"), "Field of server");
    await user.click(items.getByRole("button", { name: "Remove Updated" }));
    expect(state.save).not.toHaveBeenCalled();
    await user.click(items.getByRole("button", { name: "Save for everyone" }));
    expect(state.save).toHaveBeenCalledWith({ list: "ConfigurationItems", columns: ["name", "typeKey", "status", "lastSeenAt", "ext.server_field"] }, expect.anything());
  });

  it("goes back to the standard columns, or drops unsaved changes", async () => {
    state.defaults = { workItems: ["number", "title"], configurationItems: null };
    const user = userEvent.setup();
    await open();
    const items = card("Work items");
    expect(shown("Work items")).toEqual(["Number", "Title"]);
    await user.click(items.getByRole("button", { name: "Use the standard columns" }));
    expect(shown("Work items")).toHaveLength(9);
    await user.click(items.getByRole("button", { name: "Cancel" }));
    expect(shown("Work items")).toEqual(["Number", "Title"]);
    await user.click(items.getByRole("button", { name: "Use the standard columns" }));
    await user.click(items.getByRole("button", { name: "Save for everyone" }));
    expect(state.save).toHaveBeenCalledWith({ list: "WorkItems", columns: null }, expect.anything());
  });
});
