import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { ConfigurationPackage, MetadataImportResult } from "@/api/queries";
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
    expect(screen.getByText("This package can't be imported. Fix the entries marked below.")).toBeInTheDocument();
    expect(screen.getByText("Differs from this environment's: label.")).toBeInTheDocument();
  });
});
