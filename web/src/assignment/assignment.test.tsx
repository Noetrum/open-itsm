import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { AutomaticAssignmentPage } from "@/routes/AutomaticAssignmentPage";
import { MyAssignmentPause } from "./MyAssignmentPause";
import { startOfDayIn } from "./startOfDay";

const { change, pause, save, setChat, state } = vi.hoisted(() => ({ change: vi.fn(), pause: vi.fn(), save: vi.fn(), setChat: vi.fn(), state: { mine: { isPaused: false, until: null as string | null } } }));

const member = (personId: string, displayName: string, canWork: boolean, isPaused: boolean) => ({ personId, displayName, canWork, pause: { isPaused, until: null }, openItems: 2 });

vi.mock("@/api/queries", () => ({
  useMyAssignmentPause: () => ({ data: state.mine }),
  useChangeMyAssignmentPause: () => ({ mutate: change, isPending: false, error: null }),
  useGroups: () => ({ data: [{ id: "g-1", name: "Network" }, { id: "g-2", name: "Desk" }], error: null }),
  useAutomaticAssignment: () => ({ data: [{ group: { id: "g-1" }, mode: "InTurn" }], error: null }),
  useSetAutomaticAssignment: () => ({ mutate: save, isPending: false, error: null }),
  useChatTeams: () => ({ data: [{ id: "g-2" }], error: null }),
  useSetChatTeam: () => ({ mutate: setChat, isPending: false, error: null }),
  useAssignmentMembers: () => ({ isPending: false, isError: false, data: [member("p-1", "Ann", true, false), member("p-2", "Bo", true, true), member("p-3", "Cy", false, false)] }),
  usePauseAssignment: () => ({ mutate: pause, isPending: false, error: null }),
}));

describe("MyAssignmentPause", () => {
  beforeEach(() => change.mockReset());

  it("pauses for a while or until it's turned on", async () => {
    state.mine = { isPaused: false, until: null };
    render(<MyAssignmentPause />);
    const select = screen.getByLabelText("Automatic assignment");
    expect(select).toHaveDisplayValue("On");
    await userEvent.selectOptions(select, "Pause until tomorrow");
    expect(change).toHaveBeenLastCalledWith(startOfDayIn(1));
    await userEvent.selectOptions(select, "Pause until I turn it on");
    expect(change).toHaveBeenLastCalledWith(null);
  });

  it("turns back on", async () => {
    state.mine = { isPaused: true, until: null };
    render(<MyAssignmentPause />);
    expect(screen.getByLabelText("Automatic assignment")).toHaveDisplayValue("Paused");
    await userEvent.selectOptions(screen.getByLabelText("Automatic assignment"), "Turn on");
    expect(change).toHaveBeenLastCalledWith(undefined);
  });

  it("counts days by the local calendar", () => {
    expect(new Date(startOfDayIn(7, new Date(2026, 11, 28, 15))).toString()).toBe(new Date(2027, 0, 4).toString());
  });
});

describe("AutomaticAssignmentPage", () => {
  it("sets each team's way, and shows who takes part", async () => {
    render(<AutomaticAssignmentPage />);
    expect(screen.getByLabelText("Assign Network's tickets")).toHaveDisplayValue("In turn");
    await userEvent.selectOptions(screen.getByLabelText("Assign Desk's tickets"), "LeastOpen");
    expect(save).toHaveBeenLastCalledWith({ groupId: "g-2", mode: "LeastOpen" });

    expect(screen.getByRole("checkbox", { name: "Live chat with Desk" })).toBeChecked();
    await userEvent.click(screen.getByRole("checkbox", { name: "Live chat with Network" }));
    expect(setChat).toHaveBeenCalledWith({ groupId: "g-1", isOn: true });

    await userEvent.click(screen.getByRole("button", { name: "Members of Network" }));
    expect(screen.getByText("Can't work on tickets")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /Cy/ })).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Pause Ann" }));
    expect(pause).toHaveBeenLastCalledWith({ personId: "p-1", pause: true });
    await userEvent.click(screen.getByRole("button", { name: "Resume Bo" }));
    expect(pause).toHaveBeenLastCalledWith({ personId: "p-2", pause: false });
  });
});
