import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { countLabel, formatHours, niceMax } from "@/reports/reportModel";
import { DashboardPage } from "@/routes/DashboardPage";

const state = vi.hoisted(() => ({ calls: [] as { coreType: string; days: number }[] }));

vi.mock("@/api/queries", () => ({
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
      },
    };
  },
}));

describe("report model", () => {
  it("formats durations and rounds axes", () => {
    expect([formatHours(null), formatHours(0.5), formatHours(30.5), formatHours(72)]).toEqual(["—", "30 min", "30.5 h", "3.0 days"]);
    expect([niceMax(0), niceMax(3), niceMax(7), niceMax(13), niceMax(250)]).toEqual([1, 5, 10, 20, 500]);
    expect(countLabel("state", "Open", new Map())).toBe("In progress");
    expect(countLabel("type", "incident", new Map([["incident", "Incident"]]))).toBe("Incident");
    expect(countLabel("type", "odd", new Map())).toBe("odd");
  });
});

describe("DashboardPage", () => {
  beforeEach(() => {
    state.calls.length = 0;
  });

  it("shows headline numbers, breakdowns and a table of the daily counts", async () => {
    const user = userEvent.setup();
    render(<DashboardPage />);
    expect(screen.getByText("30.5 h")).toBeInTheDocument();
    expect(screen.getByRole("img", { name: /created and resolved per day/i })).toBeInTheDocument();
    expect(screen.getByText("P1")).toBeInTheDocument();
    expect(screen.getByText("Pending")).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Show table" }));
    const rows = within(screen.getByRole("table")).getAllByRole("row");
    expect(rows).toHaveLength(3);
    expect(rows[2]).toHaveTextContent(/2\s*3$/);

    await user.selectOptions(screen.getByLabelText("Period"), "Last 90 days");
    await user.selectOptions(screen.getByLabelText("Type"), "Changes");
    expect(state.calls.at(-1)).toEqual({ coreType: "change", days: 90 });
  });
});
