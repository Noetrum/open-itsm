import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { countLabel, formatHours, formatPercent, niceMax, openItemsFilter, timerLabel } from "@/reports/reportModel";
import { renderWithRouter } from "@/test/renderWithRouter";
import { DashboardPage } from "@/routes/DashboardPage";

const state = vi.hoisted(() => ({ calls: [] as { coreType: string; days: number }[], readScope: "All" }));

vi.mock("@/api/queries", () => ({
  useHomePage: () => ({ data: undefined }),
  useSetHomePage: () => ({ mutate: vi.fn(), isPending: false, error: null }),
  useSurveyResults: () => ({
    isPending: false,
    isError: false,
    data: [{ workItemId: "i-1", number: "INC000007", title: "Slow laptop", score: 2, comment: "Took a week", answeredAt: "2026-12-26T10:00:00Z" }],
  }),
  useMe: () => ({ data: { permissions: [{ permission: "reports.read", scopes: ["All"] }, { permission: "workitems.read", scopes: [state.readScope] }] } }),
  useTypes: () => ({ data: [{ key: "incident", name: "Incident" }] }),
  useWorkItemReport: (coreType: string, days: number) => {
    state.calls.push({ coreType, days });
    return {
      isPending: false,
      isError: false,
      data: {
        from: "2026-12-20",
        to: "2026-12-26",
        open: 5,
        openByState: [{ key: "New", count: 3 }, { key: "Pending", count: 2 }],
        openByPriority: [{ key: "1", count: 5 }],
        openByCoreType: [{ key: "incident", count: 5 }],
        daily: [
          { date: "2026-12-25", created: 4, resolved: 1 },
          { date: "2026-12-26", created: 2, resolved: 3 },
        ],
        resolved: 4,
        meanHoursToResolve: 30.5,
        openByAge: [
          { key: "lt1d", count: 1 },
          { key: "gt30d", count: 4 },
        ],
        meanOpenAgeHours: 900,
        sla: [
          { timer: "Response", metInTime: 2, missed: 1, inProgress: 0, overdue: 1, attainmentPercent: 66.7 },
          { timer: "Resolution", metInTime: 1, missed: 0, inProgress: 2, overdue: 0, attainmentPercent: 100 },
        ],
        time: { totalMinutes: 150, byTeam: [{ group: { id: "g-1", key: "net", name: "Network" }, minutes: 90 }, { group: null, minutes: 60 }], byCoreType: [{ key: "incident", minutes: 150 }] },
        satisfaction: { answers: 3, average: 3.7, scores: [1, 2, 3, 4, 5].map((s) => ({ key: String(s), count: s === 2 ? 1 : s === 5 ? 2 : 0 })) },
        openSla: [
          { timer: "Response", metInTime: 1, missed: 1, inProgress: 0, overdue: 1, attainmentPercent: 50 },
          { timer: "Resolution", metInTime: 0, missed: 3, inProgress: 2, overdue: 3, attainmentPercent: 0 },
        ],
      },
    };
  },
}));

describe("report model", () => {
  it("formats durations and rounds axes", () => {
    expect([formatHours(null), formatHours(0.5), formatHours(30.5), formatHours(72)]).toEqual(["—", "30 min", "30.5 h", "3.0 days"]);
    expect([niceMax(0), niceMax(3), niceMax(7), niceMax(13), niceMax(250)]).toEqual([1, 4, 8, 20, 400]);
    expect(countLabel("state", "Open", new Map())).toBe("In progress");
    expect(countLabel("type", "incident", new Map([["incident", "Incident"]]))).toBe("Incident");
    expect(countLabel("type", "odd", new Map())).toBe("odd");
    expect([countLabel("age", "7to30d", new Map()), countLabel("age", "odd", new Map())]).toEqual(["7–30 days", "odd"]);
    expect([formatPercent(null), formatPercent(66.7), formatPercent(100)]).toEqual(["—", "66.7%", "100%"]);
    expect([timerLabel("Response"), timerLabel("NextResponse")]).toEqual(["Response", "NextResponse"]);
  });
});

describe("DashboardPage", () => {
  beforeEach(() => {
    state.calls.length = 0;
  });

  it("shows headline numbers, breakdowns and a table of the daily counts", async () => {
    const user = userEvent.setup();
    await renderWithRouter(<DashboardPage />);
    await screen.findByRole("heading", { name: "Dashboard" });
    expect(screen.getByText("30.5 h")).toBeInTheDocument();
    expect(screen.getByRole("img", { name: /created and resolved per day/i })).toBeInTheDocument();
    expect(screen.getByText("P1")).toBeInTheDocument();
    expect(screen.getByText("Pending")).toBeInTheDocument();
    expect(screen.getByText("66.7%")).toBeInTheDocument();
    expect(screen.getByText("2 in time, 1 missed, 0 in progress")).toBeInTheDocument();
    expect(screen.getByText("Over 30 days")).toBeInTheDocument();
    expect(screen.getByText("37.5 days")).toBeInTheDocument();
    expect(screen.getByText(/1 past the response target/)).toBeInTheDocument();

    expect(screen.getByText("3.7 of 5")).toBeInTheDocument();
    expect(screen.getByText("3 ratings from requesters in the last 30 days.")).toBeInTheDocument();
    expect(screen.getByText("Took a week")).toBeInTheDocument();
    expect(screen.getByText("2 of 5, dissatisfied")).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Show table" }));
    const rows = within(screen.getByRole("table")).getAllByRole("row");
    expect(rows).toHaveLength(3);
    expect(rows[2]).toHaveTextContent(/2\s*3$/);

    await user.selectOptions(screen.getByLabelText("Period"), "Last 90 days");
    await user.selectOptions(screen.getByLabelText("Type"), "Changes");
    expect(state.calls.at(-1)).toEqual({ coreType: "change", days: 90 });
  });

  it("links counts to the items behind them only when the list would show the same ones", async () => {
    state.readScope = "All";
    const { unmount } = renderWithRouter(<DashboardPage />);
    const p1 = await screen.findByRole("link", { name: "P1" });
    // The router writes text that looks like JSON as a JSON string.
    expect(JSON.parse(new URL(p1.getAttribute("href") ?? "", "http://x").searchParams.get("filter") ?? "")).toBe(openItemsFilter({ priority: "1" }));
    expect(screen.getByRole("link", { name: "Open: 5, show them" })).toBeInTheDocument();
    unmount();

    state.readScope = "Group";
    renderWithRouter(<DashboardPage />);
    expect(await screen.findByText("P1")).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /P1|show them/ })).not.toBeInTheDocument();
  });
});
