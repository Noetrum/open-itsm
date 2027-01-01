import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { WorkItemTime as Time } from "@/api/queries";
import { formatDuration, parseDuration } from "./duration";
import { TimeSpent } from "./TimeSpent";
import { WorkItemTime } from "./WorkItemTime";

const { change, state } = vi.hoisted(() => ({ change: vi.fn(), state: { time: undefined as unknown } }));

vi.mock("@/api/queries", () => ({
  useWorkItemTime: () => ({ data: state.time }),
  useChangeWorkItemTime: () => ({ mutate: change, isPending: false, error: null }),
}));

const entry = (id: string, minutes: number, canRemove: boolean) => ({ id, person: { id: `p-${id}`, displayName: `Person ${id}` }, minutes, workedOn: "2027-01-04", comment: null, canRemove });
const show = (time: Time) => {
  state.time = time;
  return render(<WorkItemTime workItemId="w-1" />);
};

beforeEach(() => vi.clearAllMocks());

it.each([
  ["90", 90],
  ["1h 30m", 90],
  ["1h30", undefined],
  ["1:30", 90],
  ["1.5h", 90],
  ["1,5 h", 90],
  ["2 hours", 120],
  ["45 min", 45],
  ["24:00", 1440],
  ["0", undefined],
  ["25h", undefined],
  ["", undefined],
  ["soon", undefined],
  ["-5", undefined],
])("reads %j as %s minutes", (text, minutes) => expect(parseDuration(text)).toBe(minutes));

it("writes durations in hours and minutes", () => expect([45, 60, 95, 90_000].map(formatDuration)).toEqual(["45 min", "1 h", "1 h 35 min", `${(1500).toLocaleString()} h`]));

describe("WorkItemTime", () => {
  it("lists the time, and removes only your own", async () => {
    show({ canLog: true, totalMinutes: 105, entries: [entry("a", 90, true), entry("b", 15, false)] });
    expect(screen.getByText("1 h 45 min")).toBeVisible();
    await userEvent.setup().click(screen.getByRole("button", { name: /^Remove/ }));
    expect(change).toHaveBeenCalledWith({ remove: "a" });
  });

  it("logs what was typed, and asks again for something else", async () => {
    const user = userEvent.setup();
    show({ canLog: true, totalMinutes: 0, entries: [] });
    await user.type(screen.getByLabelText("Time spent"), "later");
    await user.click(screen.getByRole("button", { name: "Log time" }));
    expect(screen.getByText(/Enter a time such as/)).toBeVisible();
    expect(change).not.toHaveBeenCalled();
    await user.clear(screen.getByLabelText("Time spent"));
    await user.type(screen.getByLabelText("Time spent"), "1h 15m");
    await user.type(screen.getByLabelText("What you did"), "Called them");
    await user.click(screen.getByRole("button", { name: "Log time" }));
    expect(change.mock.calls[0]?.[0]).toEqual({ log: { minutes: 75, workedOn: null, comment: "Called them" } });
  });

  it("shows nothing to people who may neither see nor log it", () => {
    expect(show({ canLog: false, totalMinutes: null, entries: null }).container).toBeEmptyDOMElement();
  });
});

it("totals time by team", () => {
  render(<TimeSpent time={{ totalMinutes: 60, byTeam: [{ group: null, minutes: 60 }], byCoreType: [{ key: "incident", minutes: 60 }] }} days={30} typeLabel={() => "Incident"} />);
  expect(screen.getByText("No team")).toBeVisible();
  expect(screen.getByText("Incident")).toBeVisible();
});
