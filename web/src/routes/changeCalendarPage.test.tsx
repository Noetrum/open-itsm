import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { ChangeCalendarPage } from "@/routes/ChangeCalendarPage";
import { renderWithRouter } from "@/test/renderWithRouter";

const state = vi.hoisted(() => ({ filters: [] as string[], more: { hasNextPage: false, isFetchNextPageError: false }, fetchNextPage: vi.fn() }));

const change = (n: number, start: string, end: string, risk: number | null = 2) => ({
  id: `0190f000-0000-7000-8000-00000000000${n}`,
  number: `CHG00000${n}`,
  title: `Change ${n}`,
  statusLabel: "Scheduled",
  itil: { changeType: "normal", risk, plannedStartAt: start, plannedEndAt: end },
});

vi.mock("@/api/queries", () => ({
  useMe: () => ({ data: { permissions: [{ permission: "workitems.create" }] } }),
  // An administrator renamed the middle risk level.
  useType: () => ({
    data: {
      coreFields: [
        { path: "changeType", label: "Change type", kind: "Choice", choices: [{ key: "normal", label: "Normal", isActive: true }], levels: [] },
        { path: "risk", label: "Risk", kind: "Level", choices: [], levels: [{ value: 1, label: "High" }, { value: 2, label: "Moderate" }] },
      ],
    },
  }),
  useWorkItems: (filter: string) => {
    state.filters.push(filter);
    const items = [
      change(1, new Date(2027, 0, 5, 22).toISOString(), new Date(2027, 0, 6, 2).toISOString()),
      change(2, new Date(2027, 0, 6, 1).toISOString(), new Date(2027, 0, 6, 3).toISOString(), 1),
      { ...change(3, "", ""), itil: { changeType: null, risk: null, plannedStartAt: null, plannedEndAt: null } },
    ];
    return { isPending: false, isError: false, data: { pages: [{ items }] }, isFetchingNextPage: false, ...state.more, fetchNextPage: state.fetchNextPage };
  },
}));

const lastFilter = () => JSON.parse(state.filters.at(-1) ?? "{}");

describe("ChangeCalendarPage", () => {
  beforeEach(() => {
    state.filters.length = 0;
    state.more = { hasNextPage: false, isFetchNextPageError: false };
    state.fetchNextPage.mockClear();
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date(2027, 0, 6, 12));
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it("lists this week's changes by day and flags overlapping windows", async () => {
    const user = userEvent.setup();
    await renderWithRouter(<ChangeCalendarPage />);

    const days = await screen.findAllByRole("heading", { level: 2 });
    expect(days).toHaveLength(7);
    expect(screen.getByRole("link", { name: "New change" })).toHaveAttribute("href", "/work-items/new?type=change");
    expect(lastFilter().and[2][">"][1]).toBe(new Date(2027, 0, 4).toISOString());

    // Change 1 runs overnight into Wednesday, so it shows on both days; 3 has no window and isn't shown.
    expect(screen.getAllByText("CHG000001")).toHaveLength(2);
    expect(screen.getAllByText("CHG000002")).toHaveLength(1);
    expect(screen.queryByText("CHG000003")).not.toBeInTheDocument();
    expect(screen.getAllByText("Overlaps 1 other change")).toHaveLength(3);
    expect(screen.getByText("Scheduled · Normal · High risk")).toBeInTheDocument();
    expect(screen.getAllByText("Scheduled · Normal · Moderate risk")).toHaveLength(2);
    expect(screen.getAllByText("No changes")).toHaveLength(5);

    await user.click(screen.getByRole("button", { name: "Next" }));
    expect(lastFilter().and[2][">"][1]).toBe(new Date(2027, 0, 11).toISOString());
    await user.selectOptions(screen.getByLabelText("Show"), "4 weeks");
    expect(lastFilter().and[1]["<"][1]).toBe(new Date(2027, 1, 8).toISOString());
  });

  it("loads further pages but stops at one that failed", async () => {
    state.more = { hasNextPage: true, isFetchNextPageError: false };
    const { unmount } = await renderWithRouter(<ChangeCalendarPage />);
    await screen.findAllByRole("heading", { level: 2 });
    expect(state.fetchNextPage).toHaveBeenCalled();
    unmount();

    state.fetchNextPage.mockClear();
    state.more = { hasNextPage: true, isFetchNextPageError: true };
    await renderWithRouter(<ChangeCalendarPage />);
    expect(await screen.findByRole("alert")).toHaveTextContent("couldn't be loaded");
    expect(state.fetchNextPage).not.toHaveBeenCalled();
  });
});
