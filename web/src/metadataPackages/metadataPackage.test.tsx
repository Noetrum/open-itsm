import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { exportMetadataPackage, type ConfigurationPackage, type MetadataImportResult } from "@/api/queries";
import { entriesOf, missingUses, refusedEntries, selectFrom } from "@/metadataPackages/packageSelection";
import { canApply, missingSections, packageFileName, parsePackage } from "@/metadataPackages/packageModel";
import { MetadataPackagePage } from "@/routes/MetadataPackagePage";

type Mutation = { mutate: ReturnType<typeof vi.fn>; reset: ReturnType<typeof vi.fn>; isPending: boolean; error: unknown; data?: MetadataImportResult };

const state = vi.hoisted(() => ({
  calls: 0,
  check: undefined as unknown as Mutation,
  save: undefined as unknown as Mutation,
}));

vi.mock("@/api/queries", () => ({
  exportMetadataPackage: vi.fn(),
  // The page asks for two mutations, the check first, on every render.
  useImportMetadataPackage: () => (state.calls++ % 2 === 0 ? state.check : state.save),
}));

const created: MetadataImportResult = {
  applied: false,
  dryRun: true,
  items: [
    { kind: "valueList", key: "areas", outcome: "Created", messages: [] },
    { kind: "type", key: "incident", outcome: "Unchanged", messages: [] },
  ],
};

const conflicting: MetadataImportResult = {
  applied: false,
  dryRun: true,
  items: [{ kind: "field", key: "incident.impact", outcome: "Conflict", messages: ["Differs from this environment's: label."] }],
};

function mutation(data?: MetadataImportResult): Mutation {
  return { mutate: vi.fn(), reset: vi.fn(), isPending: false, error: null, data };
}

async function choose(text: string) {
  await userEvent.upload(screen.getByLabelText("Package file"), new File([text], "package.json", { type: "application/json" }));
}

describe("package model", () => {
  it("reads packages and decides when they can be applied", () => {
    expect(parsePackage('{"formatVersion": 1}')).toEqual({ pkg: { formatVersion: 1 } });
    expect(parsePackage("{")).toEqual({ error: "The file isn't valid JSON." });
    expect(parsePackage("[]")).toHaveProperty("error");
    expect(parsePackage('{"types": []}')).toHaveProperty("error");
    expect(canApply(created)).toBe(true);
    expect(canApply(conflicting)).toBe(false);
    expect(canApply({ ...created, items: [created.items[1]] })).toBe(false);
    expect(packageFileName(new Date(2026, 0, 5))).toBe("noetrum-configuration-2026-01-05.json");
  });
});

describe("missingSections", () => {
  it("names what an export left out, but not what is merely empty", () => {
    const pkg: ConfigurationPackage = {
      formatVersion: 1,
      valueLists: [],
      types: [],
      slaCalendars: [],
      slaPolicies: [],
      approvalPolicies: null,
      catalogItems: [],
      commands: [],
      automationRules: null,
      cmdbCommands: [],
    };
    expect(missingSections(pkg)).toEqual(["approval policies", "automation rules"]);
  });
});

const sample = {
  formatVersion: 1,
  valueLists: [{ key: "areas", name: "Areas" }, { key: "colors", name: "Colors" }],
  types: [
    { key: "incident", fields: [{ key: "area", listKey: "areas" }] },
    { key: "fault", name: "Fault", parentKey: "incident" },
  ],
  slaCalendars: [{ key: "office", name: "Office hours" }],
  slaPolicies: [
    { key: "plain", name: "Plain", typeKey: "incident", calendarKey: "office" },
    { key: "byarea", name: "By area", typeKey: "fault", calendarKey: "office", condition: { "==": [{ var: "ext.area" }, "x"] } },
  ],
  commands: null,
} as unknown as ConfigurationPackage;
const ids = (entries: { id: string }[]) => entries.map((e) => e.id);

describe("package selection", () => {
  it("keeps only what's chosen, and drops sections with nothing left", () => {
    const all = new Set(ids(entriesOf(sample)));
    expect(selectFrom(sample, all)).toBe(sample);
    const some = selectFrom(sample, new Set(["types:fault", "slaCalendars:office"]));
    expect(some).toMatchObject({ formatVersion: 1, valueLists: null, slaPolicies: null, commands: null });
    expect(some.types?.map((t) => t.key)).toEqual(["fault"]);
    expect(some.slaCalendars).toHaveLength(1);
  });

  it("finds what the chosen entries use, also through each other", () => {
    expect(ids(missingUses(sample, new Set(["slaPolicies:byarea"])))).toEqual(["valueLists:areas", "types:incident", "types:fault", "slaCalendars:office"]);
    // Built-in types exist everywhere, so one is only needed for a field the package adds.
    expect(ids(missingUses(sample, new Set(["slaPolicies:plain"])))).toEqual(["slaCalendars:office"]);
  });

  it("copes with files that hold anything", () => {
    const odd = { formatVersion: 1, types: "x", valueLists: [null, { name: "No key" }, { key: "a" }], commands: [{ key: "c", typeKey: 3 }] } as unknown as ConfigurationPackage;
    expect(ids(entriesOf(odd))).toEqual(["valueLists:a", "commands:c"]);
    expect(missingUses(odd, new Set(["commands:c"]))).toEqual([]);
    // What can't be listed goes along for the server to refuse.
    expect(selectFrom(odd, new Set())).toMatchObject({ types: "x", valueLists: [null, { name: "No key" }], commands: null });
  });

  it("counts a refused field for its type", () => {
    expect([...refusedEntries(conflicting)]).toEqual(["types:incident"]);
    expect(refusedEntries(created).size).toBe(0);
  });
});

describe("MetadataPackagePage", () => {
  beforeEach(() => {
    state.calls = 0;
    state.check = mutation();
    state.save = mutation();
  });

  it("checks a chosen package before anything is imported", async () => {
    render(<MetadataPackagePage />);
    await choose('{"formatVersion": 1, "types": []}');
    await waitFor(() => expect(state.check.mutate).toHaveBeenCalledWith({ pkg: { formatVersion: 1, types: [] }, dryRun: true, update: false }));
    expect(state.save.mutate).not.toHaveBeenCalled();
  });

  it("checks again in update mode and imports in the mode it checked", async () => {
    state.check = mutation(created);
    render(<MetadataPackagePage />);
    await choose('{"formatVersion": 1}');
    await userEvent.click(screen.getByRole("checkbox", { name: /update existing definitions/i }));
    expect(state.check.mutate).toHaveBeenLastCalledWith({ pkg: { formatVersion: 1 }, dryRun: true, update: true });
    await userEvent.click(screen.getByRole("button", { name: "Import" }));
    expect(state.save.mutate).toHaveBeenCalledWith({ pkg: { formatVersion: 1 }, dryRun: false, update: true });
  });

  it("checks a changed selection again before it can be imported", async () => {
    state.check = mutation(created);
    render(<MetadataPackagePage />);
    await choose(JSON.stringify(sample));
    await userEvent.click(await screen.findByRole("checkbox", { name: "All value lists" }));
    expect(screen.queryByRole("button", { name: "Import" })).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Check selection" }));
    const pkg = { ...sample, valueLists: null };
    expect(state.check.mutate).toHaveBeenLastCalledWith({ pkg, dryRun: true, update: false });
    await userEvent.click(screen.getByRole("button", { name: "Import" }));
    expect(state.save.mutate).toHaveBeenCalledWith({ pkg, dryRun: false, update: false });
  });

  it("can leave out what can't be imported", async () => {
    state.check = mutation(conflicting);
    render(<MetadataPackagePage />);
    await choose(JSON.stringify(sample));
    await userEvent.click(await screen.findByRole("button", { name: "Leave out what can't be imported" }));
    const sent = state.check.mutate.mock.lastCall?.[0] as { pkg: ConfigurationPackage };
    expect(sent.pkg.types?.map((t) => t.key)).toEqual(["fault"]);
    expect(sent.pkg.valueLists).toHaveLength(2);
  });

  it("exports what's chosen, and offers what that uses", async () => {
    vi.mocked(exportMetadataPackage).mockResolvedValue(sample);
    const files: Blob[] = [];
    vi.stubGlobal("URL", Object.assign(URL, { createObjectURL: (file: Blob) => (files.push(file), "blob:x"), revokeObjectURL: vi.fn() }));
    vi.spyOn(HTMLAnchorElement.prototype, "click").mockImplementation(() => undefined);
    render(<MetadataPackagePage />);
    await userEvent.click(screen.getByRole("button", { name: "Choose what to export" }));
    expect(await screen.findByText(/Not listed: .*commands/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Select none" }));
    expect(screen.getByRole("button", { name: "Download package" })).toBeDisabled();
    await userEvent.click(screen.getByRole("checkbox", { name: /Plain/, hidden: true }));
    await userEvent.click(screen.getByRole("button", { name: "Select these too" }));
    await userEvent.click(screen.getByRole("button", { name: "Download package" }));
    const pkg = JSON.parse((await files[0]?.text()) ?? "") as ConfigurationPackage;
    expect(ids(entriesOf(pkg))).toEqual(["slaCalendars:office", "slaPolicies:plain"]);
    vi.restoreAllMocks();
  });

  it("rejects files that aren't packages without sending them", async () => {
    render(<MetadataPackagePage />);
    await choose("not json");
    expect(await screen.findByRole("alert")).toHaveTextContent("The file isn't valid JSON.");
    expect(state.check.mutate).not.toHaveBeenCalled();
  });

  it("imports a clean package and explains a conflicting one", async () => {
    state.check = mutation(created);
    const { unmount } = render(<MetadataPackagePage />);
    await choose('{"formatVersion": 1}');
    await userEvent.click(screen.getByRole("button", { name: "Import" }));
    expect(state.save.mutate).toHaveBeenCalledWith({ pkg: { formatVersion: 1 }, dryRun: false, update: false });
    expect(screen.getByText("1 will be added · 1 already the same")).toBeInTheDocument();
    unmount();

    state.calls = 0;
    state.check = mutation(conflicting);
    render(<MetadataPackagePage />);
    expect(screen.queryByRole("button", { name: "Import" })).not.toBeInTheDocument();
    expect(screen.getByText("This package can't be imported. Fix the entries marked below, or leave them out.")).toBeInTheDocument();
    expect(screen.getByText("Differs from this environment's: label.")).toBeInTheDocument();
  });
});
