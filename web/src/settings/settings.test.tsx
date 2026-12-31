import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { ApiError } from "@/api/client";
import type { SystemSetting } from "@/api/queries";
import { SettingsPage } from "@/routes/SettingsPage";
import { renderWithRouter } from "@/test/renderWithRouter";
import { parseSetting } from "./settingModel";

const links: SystemSetting = {
  key: "cmdb.max_links_per_work_item",
  name: "Configuration items per ticket",
  description: "How many one ticket can have.",
  value: 100,
  defaultValue: 100,
  minimum: 1,
  maximum: 1000,
  isCustomized: false,
  isSwitch: false,
  etag: '"0"',
};
const rows: SystemSetting = { ...links, key: "workitems.max_export_rows", name: "Work items per CSV export", value: 9000, defaultValue: 5000, maximum: 25000, isCustomized: true, etag: '"7"' };
const outsiders: SystemSetting = { ...links, key: "watchers.allow_without_access", name: "Watchers who can't open the ticket", value: 0, defaultValue: 0, minimum: 0, maximum: 1, isSwitch: true, etag: '"3"' };

const state = vi.hoisted(() => ({ save: vi.fn(), reset: vi.fn(), saveError: null as Error | null }));
vi.mock("@/api/queries", () => ({
  useSystemSettings: () => ({ isPending: false, isError: false, data: [links, rows, outsiders] }),
  useSaveSystemSetting: () => ({ mutate: state.save, reset: vi.fn(), isPending: false, error: state.saveError }),
  useResetSystemSetting: () => ({ mutate: state.reset, reset: vi.fn(), isPending: false, error: null }),
}));

describe("parseSetting", () => {
  it("takes whole numbers in the range only", () => {
    expect(parseSetting(" 250 ", links)).toEqual({ value: 250 });
    for (const text of ["", "0", "1001", "2.5", "-3", "1e2", "ten"]) expect(parseSetting(text, links)).toEqual({ error: "Enter a whole number from 1 to 1000." });
  });
});

describe("SettingsPage", () => {
  beforeEach(() => {
    vi.clearAllMocks();
    state.saveError = null;
  });

  it("saves one setting with the version it was read at", async () => {
    const user = userEvent.setup();
    renderWithRouter(<SettingsPage />);
    const input = await screen.findByRole("textbox", { name: "Configuration items per ticket" });
    await user.clear(input);
    await user.type(input, "250{Enter}");
    expect(state.save).toHaveBeenCalledExactlyOnceWith({ key: links.key, etag: '"0"', value: 250 });
  });

  it("explains a value out of range instead of sending it", async () => {
    const user = userEvent.setup();
    renderWithRouter(<SettingsPage />);
    const input = await screen.findByRole("textbox", { name: "Configuration items per ticket" });
    await user.clear(input);
    await user.type(input, "5000{Enter}");
    expect(state.save).not.toHaveBeenCalled();
    expect(input).toBeInvalid();
    expect(input).toHaveAccessibleDescription(/Enter a whole number from 1 to 1000/);
  });

  it("offers on and off for a switch", async () => {
    const user = userEvent.setup();
    renderWithRouter(<SettingsPage />);
    const choice = await screen.findByRole("combobox", { name: outsiders.name });
    expect(choice).toHaveDisplayValue("Off");
    expect(choice).toHaveAccessibleDescription(/The default is off\.$/);
    await user.selectOptions(choice, "On");
    await user.click(within(screen.getByRole("form", { name: outsiders.name })).getByRole("button", { name: "Save" }));
    expect(state.save).toHaveBeenCalledExactlyOnceWith({ key: outsiders.key, etag: '"3"', value: 1 });
  });

  it("offers a reset only for settings changed from their default", async () => {
    const user = userEvent.setup();
    renderWithRouter(<SettingsPage />);
    await user.click(await screen.findByRole("button", { name: "Reset to default" }));
    expect(state.reset).toHaveBeenCalledExactlyOnceWith({ key: rows.key, etag: '"7"' });
  });

  it("says when someone else changed the setting first", async () => {
    state.saveError = new ApiError(412, { detail: "It changed since you read it." });
    renderWithRouter(<SettingsPage />);
    expect((await screen.findAllByRole("alert"))[0]).toHaveTextContent("Someone else changed this setting");
  });
});
