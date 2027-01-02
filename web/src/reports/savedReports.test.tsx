import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { ReportDefinition, ReportFigures, SavedDashboard, SavedReport } from "@/api/queries";
import { NewReportPage, ReportPage } from "@/routes/ReportPage";
import { SavedDashboardPage } from "@/routes/SavedDashboardPage";
import { renderWithRouter } from "@/test/renderWithRouter";
import { ReportChart } from "./ReportChart";
import { axisMax, categoryColors, describeReport, slicesOf, fits, newReport, settle } from "./savedReportModel";

const { saveReport, saveDashboard, state } = vi.hoisted(() => ({
  saveReport: vi.fn<(change: { request: { name: string; definition: ReportDefinition }; existing?: object }, options?: { onSuccess: (saved: { id: string }) => void }) => void>(),
  saveDashboard: vi.fn<(change: { request: { tiles: object[] }; existing?: object }) => void>(),
  state: { permissions: [] as { permission: string }[], canEdit: true },
}));

const byTeam: SavedReport = {
  id: "s-1",
  name: "Tickets by team",
  description: null,
  definition: newReport,
  sharing: { audience: "Private", roles: [] },
  owner: { id: "p-1", displayName: "Ann" },
  isMine: true,
  canEdit: true,
  version: 4,
} as unknown as SavedReport;
const perWeek = { ...byTeam, id: "s-2", name: "Tickets per week", definition: settle({ ...newReport, interval: "Week" }) };
const board = {
  id: "d-1",
  name: "Monday",
  description: null,
  tiles: [
    { reportId: "s-1", isWide: false, report: byTeam },
    { reportId: "s-9", isWide: false, report: null },
  ],
  sharing: { audience: "Private", roles: [] },
  owner: { id: "p-1", displayName: "Ann" },
  isMine: true,
  canEdit: true,
  version: 2,
} as unknown as SavedDashboard;

const series = (label: string, values: (number | null)[], isOther = false) => ({ key: isOther ? null : label, label, isOther, values });
const figures: ReportFigures = {
  from: "2026-12-01",
  to: "2026-12-31",
  total: 15,
  categories: [
    { key: "g-1", label: "Operations", isOther: false, filter: '{"==":[{"var":"assignmentGroupId"},"g-1"]}' },
    { key: "g-2", label: "Network", isOther: false, filter: null },
  ],
  series: [series("Tickets", [12, 3])],
  leftOut: 0,
} as unknown as ReportFigures;

const loaded = <T,>(data: T) => ({ isPending: false, isError: false, isPlaceholderData: false, error: null, data });
vi.mock("@/api/queries", () => ({
  useHomePage: () => ({ data: undefined }),
  useSetHomePage: () => ({ mutate: vi.fn(), isPending: false, error: null }),
  useMe: () => ({ data: { permissions: state.permissions } }),
  useMyPerson: () => ({ data: undefined }),
  useReportRoles: () => loaded([{ key: "agent", name: "Agent" }]),
  useSavedReport: () => loaded({ ...byTeam, canEdit: state.canEdit }),
  useSavedReports: () => loaded([byTeam, perWeek]),
  useReportFigures: () => loaded(figures),
  useReportPreview: () => loaded(figures),
  useSaveReport: () => ({ mutate: saveReport, isPending: false, error: null }),
  useDeleteReport: () => ({ mutate: vi.fn(), isPending: false, error: null }),
  useSavedDashboard: () => loaded(board),
  useSaveDashboard: () => ({ mutate: saveDashboard, isPending: false, error: null }),
  useDeleteDashboard: () => ({ mutate: vi.fn(), isPending: false, error: null }),
  useTypes: () => loaded([]),
  useType: () => loaded(undefined),
}));

beforeEach(() => {
  vi.clearAllMocks();
  state.permissions = [];
  state.canEdit = true;
});

describe("settle", () => {
  it("drops what a measure can't use, and shows a lone figure as a number", () =>
    expect(settle({ ...newReport, measure: "Rating", groupBy: "assigneeId", splitBy: "priority" })).toMatchObject({ groupBy: null, splitBy: null, form: "Number" }));
  it("gives a report over time a period and an interval that fit", () => {
    expect(settle({ ...newReport, days: null, interval: "Day" })).toMatchObject({ days: 30, groupBy: null, interval: "Day" });
    expect(settle({ ...newReport, days: 365, interval: "Day" }).interval).toBe("Week");
  });
  it("turns lines into bars when it's no longer over time", () => expect(settle({ ...newReport, form: "Lines" }).form).toBe("Bars"));
  it("turns a chart into bars when its form no longer makes sense", () => {
    const pie = settle({ ...newReport, form: "Pie" });
    expect(pie.form).toBe("Pie");
    expect(settle({ ...pie, splitBy: "priority" }).form).toBe("Bars");
    expect(settle({ ...pie, measure: "Rating" }).form).toBe("Bars");
    expect(settle({ ...pie, interval: "Week" }).form).toBe("Bars");
    expect(settle({ ...newReport, form: "Columns", splitBy: "priority" }).form).toBe("Columns");
    expect(settle({ ...newReport, form: "Columns", interval: "Week" }).form).toBe("Bars");
  });
  it("knows what fits", () => expect([fits(90, "Day"), fits(365, "Week"), fits(730, "Week")]).toEqual([false, true, false]));
});

it("puts a report in words", () => expect(describeReport({ ...newReport, splitBy: "priority" })).toBe("Number of tickets by team and priority, last 30 days"));
it("always shows ratings out of five", () => expect(axisMax("Rating", 2)).toBe(5));

const countsBy = (counts: Record<string, number>, other = 0, none = 0) =>
  ({
    ...figures,
    total: Object.values(counts).reduce((a, b) => a + b, other + none),
    categories: [
      ...Object.keys(counts).map((key) => ({ key, label: key, isOther: false, filter: null })),
      { key: null, label: "No group", isOther: false, filter: null },
      { key: null, label: "Other", isOther: true, filter: null },
    ],
    series: [series("Tickets", [...Object.values(counts), none, other])],
  }) as unknown as ReportFigures;
const ten = { a: 1, b: 20, c: 30, d: 40, e: 50, f: 60, g: 70, h: 80, i: 90, j: 2 };

describe("chart colors", () => {
  it("go to the largest values, in reading order, and no two share one", () => {
    const colors = categoryColors(countsBy(ten, 5, 5), "assignmentGroupId").map((c) => c.bg);
    expect(colors.slice(1, 9)).toEqual([1, 2, 3, 4, 5, 6, 7, 8].map((n) => `bg-series-${n}`));
    expect([colors[0], colors[9]]).toEqual([colors[11], colors[11]]);
    expect(colors[10]).not.toBe(colors[11]);
  });

  it("stay the same for a priority or state, whatever else is shown", () => {
    expect(categoryColors(countsBy({ "1": 1, "3": 5 }), "priority").slice(0, 2).map((c) => c.bg)).toEqual(["bg-rank-1", "bg-rank-3"]);
    expect(categoryColors(countsBy({ Pending: 5 }), "stateCategory")[0]?.bg).toBe("bg-series-3");
  });

  it("put what has none in one slice, and the slices make a whole", () => {
    const slices = slicesOf(countsBy(ten, 5, 0), "assignmentGroupId");
    expect(slices).toHaveLength(9);
    expect(slices.at(-1)).toMatchObject({ value: 8, category: { label: "Other", filter: null } });
    expect(slices.reduce((sum, s) => sum + s.share, 0)).toBeCloseTo(1);
  });
});

describe("ReportChart", () => {
  it("shows a pie with each value's figure and share", async () => {
    await renderWithRouter(<ReportChart label="By team" definition={{ ...newReport, form: "Pie" }} figures={figures} />);
    expect(await screen.findByRole("img", { name: "By team" })).toBeVisible();
    expect(within(screen.getByRole("list", { name: "Legend" })).getAllByRole("listitem").map((i) => i.textContent)).toEqual(["Operations1280%", "Network320%"]);
    await userEvent.click(screen.getByRole("button", { name: "Show table" }));
    expect(screen.getByRole("row", { name: /Operations/ })).toBeVisible();
  });

  it("shows vertical bars with their names and figures", async () => {
    await renderWithRouter(<ReportChart label="By team" definition={{ ...newReport, form: "Columns" }} figures={figures} />);
    expect((await screen.findAllByRole("listitem")).map((i) => i.textContent)).toEqual(["12Operations", "3Network"]);
  });

  it("names each series and switches to a table with totals", async () => {
    const split = { ...figures, series: [series("High", [8, 1]), series("Other", [4, 2], true)] } as unknown as ReportFigures;
    await renderWithRouter(<ReportChart label="By team" definition={{ ...newReport, splitBy: "priority" }} figures={split} />);
    expect(within(await screen.findByRole("list", { name: "Legend" })).getByText("High")).toBeVisible();
    await userEvent.click(screen.getByRole("button", { name: "Show table" }));
    expect(within(screen.getByRole("row", { name: /Operations/ })).getAllByRole("cell").map((c) => c.textContent)).toEqual(["8", "4", "12"]);
  });

  it("doesn't link to tickets when the list could show others", async () => {
    await renderWithRouter(<ReportChart label="By team" definition={newReport} figures={figures} />);
    expect(await screen.findByText("Operations")).toBeVisible();
    expect(screen.queryByRole("link", { name: "Operations" })).not.toBeInTheDocument();
  });

  it("says when there's nothing to show", async () => {
    await renderWithRouter(<ReportChart label="By team" definition={newReport} figures={{ ...figures, total: 0 }} />);
    expect(await screen.findByText("Nothing to show for this period.")).toBeVisible();
  });
});

describe("the report editor", () => {
  it("offers only choices that go together, and saves them", async () => {
    await renderWithRouter(<NewReportPage />);
    await userEvent.type(await screen.findByLabelText(/^Name/), "Ratings");
    expect(within(screen.getByLabelText("As")).getAllByRole("option").map((o) => o.textContent)).toEqual(["Horizontal bars", "Vertical bars", "Pie", "Table"]);
    await userEvent.selectOptions(screen.getByLabelText("By"), "Assignee");
    await userEvent.selectOptions(screen.getByLabelText("Show"), "Mean rating");
    expect(within(screen.getByLabelText("By")).queryByRole("option", { name: "Assignee" })).not.toBeInTheDocument();
    expect(screen.queryByLabelText("Split by")).not.toBeInTheDocument();
    await userEvent.selectOptions(screen.getByLabelText("By"), "Month");
    expect(screen.queryByLabelText("Who sees it")).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Save report" }));
    expect(saveReport.mock.calls[0]?.[0].request).toMatchObject({ name: "Ratings", definition: { measure: "Rating", groupBy: null, interval: "Month", form: "Lines" }, sharing: { audience: "Private" } });
  });

  it("sends the version it was opened with", async () => {
    state.permissions = [{ permission: "reports.share" }];
    await renderWithRouter(<ReportPage id="s-1" />);
    await userEvent.click(await screen.findByRole("button", { name: "Edit" }));
    await userEvent.selectOptions(screen.getByLabelText("Who sees it"), "Some roles");
    await userEvent.click(screen.getByLabelText("Agent"));
    await userEvent.click(screen.getByRole("button", { name: "Save report" }));
    expect(saveReport.mock.calls[0]?.[0]).toMatchObject({ existing: { id: "s-1", version: 4 }, request: { sharing: { audience: "Roles", roles: ["agent"] } } });
  });

  it("lets others only copy a shared report", async () => {
    state.canEdit = false;
    await renderWithRouter(<ReportPage id="s-1" />);
    expect(await screen.findByRole("button", { name: "Make a copy" })).toBeVisible();
    expect(screen.queryByRole("button", { name: "Edit" })).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Make a copy" }));
    await userEvent.click(screen.getByRole("button", { name: "Save report" }));
    expect(saveReport.mock.calls[0]?.[0].existing).toBeUndefined();
  });
});

it("opens a new report once it's saved", async () => {
  saveReport.mockImplementationOnce((_, options) => options?.onSuccess({ id: "s-5" }));
  const { router } = await renderWithRouter(<NewReportPage />);
  await userEvent.type(await screen.findByLabelText(/^Name/), "New");
  await userEvent.click(screen.getByRole("button", { name: "Save report" }));
  await waitFor(() => expect(router.state.location.pathname).toBe("/reports/s-5"));
});

describe("SavedDashboardPage", () => {
  it("shows its reports and says when some are missing", async () => {
    await renderWithRouter(<SavedDashboardPage id="d-1" />);
    expect(await screen.findByText("Tickets by team")).toBeVisible();
    expect(screen.getByText(/1 report isn't shown/)).toBeVisible();
  });

  it("adds, moves and removes reports", async () => {
    await renderWithRouter(<SavedDashboardPage id="d-1" />);
    await userEvent.click(await screen.findByRole("button", { name: "Edit" }));
    await userEvent.selectOptions(screen.getByLabelText("Add a report"), "Tickets per week");
    await userEvent.click(screen.getByRole("button", { name: "Remove A report you can't see" }));
    await userEvent.click(screen.getByRole("button", { name: "Move Tickets per week up" }));
    await userEvent.click(screen.getByRole("button", { name: "Save dashboard" }));
    await waitFor(() => expect(saveDashboard).toHaveBeenCalled());
    expect(saveDashboard.mock.calls[0]?.[0]).toMatchObject({
      existing: { id: "d-1", version: 2 },
      request: { tiles: [{ reportId: "s-2", isWide: true }, { reportId: "s-1", isWide: false }] },
    });
  });
});
