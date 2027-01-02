import { screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { exportReports, type ReportFile, type ReportImportItem, type ReportImportResult } from "@/api/queries";
import { saveBlob } from "@/lib/saveBlob";
import { ReportTransferPage } from "@/routes/ReportTransferPage";
import { renderWithRouter } from "@/test/renderWithRouter";
import { canImport, describeCounts, parseReportFile, selectFrom } from "./reportFileModel";

type Mutation = { mutate: ReturnType<typeof vi.fn>; reset: ReturnType<typeof vi.fn>; isPending: boolean; error: unknown; data?: ReportImportResult };

const state = vi.hoisted(() => ({ calls: 0, check: undefined as unknown as Mutation, save: undefined as unknown as Mutation, permissions: [] as { permission: string }[] }));

vi.mock("@/lib/saveBlob", () => ({ saveBlob: vi.fn() }));
vi.mock("@/api/queries", () => ({
  exportReports: vi.fn(),
  useMe: () => ({ data: { permissions: state.permissions } }),
  useReportRoles: () => ({ data: [{ key: "team_lead", name: "Team Lead" }] }),
  // The page asks for two mutations, the check first, on every render.
  useImportReports: () => (state.calls++ % 2 === 0 ? state.check : state.save),
}));

const file = {
  formatVersion: 1,
  reports: [
    { key: "a", name: "By team" },
    { key: "b", name: "By type" },
  ],
  dashboards: [{ key: "a", name: "Monday", tiles: [{ report: "a", isWide: true }, { report: "b", isWide: false }], missingReports: 1 }],
} as unknown as ReportFile;

const item = (kind: string, key: string, outcome: ReportImportItem["outcome"] = "Created", messages: string[] = []): ReportImportItem => ({
  kind,
  key,
  name: key,
  outcome,
  sharing: { audience: "Private", roles: [] },
  messages,
});
const result = (...items: ReportImportItem[]): ReportImportResult => ({ applied: false, dryRun: true, items });
const mutation = (data?: ReportImportResult): Mutation => ({ mutate: vi.fn(), reset: vi.fn(), isPending: false, error: null, data });

const choose = async (text: string) => userEvent.upload(await screen.findByLabelText("File"), new File([text], "reports.json", { type: "application/json" }));

beforeEach(() => {
  state.calls = 0;
  state.check = mutation();
  state.save = mutation();
  state.permissions = [];
  vi.mocked(saveBlob).mockClear();
});

describe("report files", () => {
  it("reads exports and nothing else", () => {
    expect(parseReportFile(JSON.stringify(file))).toEqual({ file });
    for (const bad of ["{", "[]", '{"formatVersion":1}', '{"reports":[]}', '{"formatVersion":1,"reports":[null]}', '{"formatVersion":1,"dashboards":[{"key":"a","name":"A","tiles":[1]}]}']) {
      expect(parseReportFile(bad)).toHaveProperty("error");
    }
  });

  it("takes reports that aren't chosen off the dashboards, and counts them", () => {
    const chosen = selectFrom(file, new Set(["report:b", "dashboard:a"]));
    expect(chosen.reports?.map((r) => r.key)).toEqual(["b"]);
    expect(chosen.dashboards?.[0]).toMatchObject({ tiles: [{ report: "b", isWide: false }], missingReports: 2 });
  });

  it("counts only what there is", () => {
    expect(describeCounts([{ kind: "report" }])).toBe("1 report");
    expect(describeCounts([{ kind: "dashboard" }, { kind: "report" }, { kind: "dashboard" }])).toBe("1 report and 2 dashboards");
  });

  it("can be imported when something is new and nothing is refused", () => {
    expect(canImport(result(item("report", "a"), item("report", "b", "Unchanged")))).toBe(true);
    expect(canImport(result(item("report", "b", "Unchanged")))).toBe(false);
    expect(canImport(result(item("report", "a"), item("report", "b", "Invalid")))).toBe(false);
  });
});

describe("ReportTransferPage", () => {
  it("downloads the chosen level and says what dashboards lack", async () => {
    vi.mocked(exportReports).mockResolvedValue(file);
    renderWithRouter(<ReportTransferPage />);
    await userEvent.selectOptions(await screen.findByLabelText("Which reports and dashboards"), "Roles");
    await userEvent.click(screen.getByRole("button", { name: "Download" }));
    expect(await screen.findByText(/Downloaded 2 reports and 1 dashboard\. Left out .*: 1\./)).toBeInTheDocument();
    expect(exportReports).toHaveBeenCalledWith("Roles");
    expect(JSON.parse(await vi.mocked(saveBlob).mock.calls[0][0].text())).toEqual(file);
    expect(vi.mocked(saveBlob).mock.calls[0][1]).toMatch(/^noetrum-reports-\d{4}-\d\d-\d\d\.json$/);
  });

  it("doesn't download an empty file", async () => {
    vi.mocked(exportReports).mockResolvedValue({ formatVersion: 1, reports: [], dashboards: [] });
    renderWithRouter(<ReportTransferPage />);
    await userEvent.click(await screen.findByRole("button", { name: "Download" }));
    expect(await screen.findByText("There's nothing to export at this level.")).toBeInTheDocument();
    expect(saveBlob).not.toHaveBeenCalled();
  });

  it("checks the file, checks again after each change, and imports what it checked", async () => {
    state.check = mutation(result(item("report", "a"), item("report", "b"), item("dashboard", "a")));
    renderWithRouter(<ReportTransferPage />);
    await choose(JSON.stringify(file));
    await waitFor(() => expect(state.check.mutate).toHaveBeenCalledWith({ file: selectFrom(file, new Set(["report:a", "report:b", "dashboard:a"])), dryRun: true, sharing: "Private" }));
    expect(screen.queryByLabelText("Who sees them")).not.toBeInTheDocument();
    await userEvent.click(await screen.findByRole("checkbox", { name: "By type" }));
    const rest = selectFrom(file, new Set(["report:a", "dashboard:a"]));
    expect(state.check.mutate).toHaveBeenLastCalledWith({ file: rest, dryRun: true, sharing: "Private" });
    expect(state.save.mutate).not.toHaveBeenCalled();
    await userEvent.click(screen.getByRole("button", { name: "Import" }));
    expect(state.save.mutate).toHaveBeenCalledWith({ file: rest, dryRun: false, sharing: "Private" });
  });

  it("lets people who can share keep the file's sharing", async () => {
    state.permissions = [{ permission: "reports.share" }];
    const shared = { ...item("report", "a"), sharing: { audience: "Roles" as const, roles: ["team_lead"] } };
    state.check = mutation(result(shared));
    renderWithRouter(<ReportTransferPage />);
    await choose(JSON.stringify(file));
    await userEvent.selectOptions(screen.getByLabelText("Who sees them"), "AsFile");
    expect(state.check.mutate).toHaveBeenLastCalledWith(expect.objectContaining({ dryRun: true, sharing: "AsFile" }));
    expect(await screen.findByText("Team Lead")).toBeInTheDocument();
  });

  it("explains what's refused and can leave it out", async () => {
    state.check = mutation(result(item("report", "a", "Invalid", ["Conditions: No group has the key 'ops' here."]), item("report", "b"), item("dashboard", "a")));
    renderWithRouter(<ReportTransferPage />);
    await choose(JSON.stringify(file));
    expect(await screen.findByText(/No group has the key 'ops'/)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Import" })).toBeDisabled();
    await userEvent.click(screen.getByRole("button", { name: "Leave out what can't be added" }));
    expect(state.check.mutate).toHaveBeenLastCalledWith({ file: selectFrom(file, new Set(["report:b", "dashboard:a"])), dryRun: true, sharing: "Private" });
  });

  it("says what was imported", async () => {
    state.save = mutation({ applied: true, dryRun: false, items: [item("report", "a"), item("report", "b", "Unchanged"), item("dashboard", "a")] });
    renderWithRouter(<ReportTransferPage />);
    await choose(JSON.stringify(file));
    expect(await screen.findByText(/Imported 1 report and 1 dashboard\./)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Go to reports" })).toBeInTheDocument();
  });
});
