import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import type { SlaTimer, WorkItemSla } from "@/api/queries";
import { CalendarForm } from "./CalendarForm";
import { SlaTimers } from "./SlaTimers";
import { buildCalendarRequest, buildPolicyRequest, formatMinutes, officeHours, timerState, timerSummary, timerToWatch } from "./slaModel";

const running: SlaTimer = {
  kind: "Response",
  status: "Running",
  targetMinutes: 60,
  elapsedMinutes: 45,
  remainingMinutes: 15,
  isBreached: false,
  startedAt: "2027-01-04T09:00:00Z",
  dueAt: "2027-01-04T10:00:00Z",
  metAt: null,
  calendarKey: "uk_office",
  calendarName: "UK office",
};

const sla: WorkItemSla = {
  workItemId: "0190f0a0-0000-7000-8000-000000000001",
  policyKey: "p1",
  policyName: "P1 incidents",
  timers: [
    running,
    { ...running, kind: "Resolution", status: "Paused", targetMinutes: 480, elapsedMinutes: 500, remainingMinutes: -20, isBreached: true, dueAt: "2027-01-05T09:00:00Z" },
  ],
};

describe("formatMinutes", () => {
  it("shows hours and minutes", () => {
    expect(formatMinutes(0)).toBe("0m");
    expect(formatMinutes(45)).toBe("45m");
    expect(formatMinutes(120)).toBe("2h");
    expect(formatMinutes(1530)).toBe("25h 30m");
    expect(formatMinutes(-20)).toBe("20m");
  });
});

describe("timerState", () => {
  it("puts breaches first and tolerates statuses it doesn't know", () => {
    expect(timerState({ status: "Running", isBreached: false }).label).toBe("On track");
    expect(timerState({ status: "Paused", isBreached: false }).label).toBe("Paused");
    expect(timerState({ status: "Met", isBreached: false }).label).toBe("Met");
    expect(timerState({ status: "Met", isBreached: true }).label).toBe("Met late");
    expect(timerState({ status: "Running", isBreached: true })).toEqual({ label: "Breached", tone: "bad" });
    expect(timerState({ status: "Suspended" as SlaTimer["status"], isBreached: false }).label).toBe("Suspended");
  });
});

describe("timerToWatch", () => {
  const next = { ...running, kind: "Resolution" as const, dueAt: "2027-01-04T12:00:00Z" };
  const met: SlaTimer = { ...running, status: "Met", dueAt: null };
  const paused: SlaTimer = { ...next, status: "Paused", dueAt: null };
  const overdue: SlaTimer = { ...next, isBreached: true, remainingMinutes: -5 };

  it("picks a missed target first, then the one due next, then a paused one", () => {
    expect(timerToWatch([running, overdue])).toBe(overdue);
    expect(timerToWatch([next, running])).toBe(running);
    expect(timerToWatch([paused, running])).toBe(running);
    expect(timerToWatch([met, paused])).toBe(paused);
    expect(timerToWatch([{ ...met, isBreached: true }, next])).toBe(next);
  });

  it("shows a late one once every target is met, and nothing without timers", () => {
    const late = { ...met, isBreached: true };
    expect(timerToWatch([late, met])).toBe(late);
    expect(timerToWatch([met])).toBe(met);
    expect(timerToWatch([])).toBeUndefined();
  });
});

describe("timerSummary", () => {
  it("says how long is left and warns when it's close", () => {
    expect(timerSummary({ ...running, elapsedMinutes: 10, remainingMinutes: 50 })).toEqual({ label: "Response: 50m left", tone: "ok" });
    expect(timerSummary(running)).toEqual({ label: "Response: 15m left", tone: "warn" });
    expect(timerSummary({ ...running, status: "Paused" })).toEqual({ label: "Response: 15m left, paused", tone: "done" });
    expect(timerSummary({ ...running, isBreached: true, remainingMinutes: -90 })).toEqual({ label: "Response: over by 1h 30m", tone: "bad" });
    expect(timerSummary({ ...running, status: "Met" })).toEqual({ label: "Met", tone: "done" });
  });
});

describe("SlaTimers", () => {
  it("shows each timer's state, time used and what's left", () => {
    render(<SlaTimers sla={sla} />);

    expect(screen.getByText("Policy: P1 incidents")).toBeInTheDocument();
    const response = screen.getByRole("listitem", { name: "Response SLA" });
    expect(within(response).getByText("On track")).toBeInTheDocument();
    expect(within(response).getByText(/45m of 1h business time · 15m left/)).toBeInTheDocument();
    expect(within(response).getByRole("progressbar")).toHaveAttribute("aria-valuenow", "75");

    const resolution = screen.getByRole("listitem", { name: "Resolution SLA" });
    expect(within(resolution).getByText("Breached")).toBeInTheDocument();
    expect(within(resolution).getByText(/overdue by 20m/)).toBeInTheDocument();
    expect(within(resolution).getByText(/^Was due/)).toBeInTheDocument();
    expect(within(resolution).getByRole("progressbar")).toHaveAttribute("aria-valuenow", "100");
  });

  it("says when no SLA applies", () => {
    render(<SlaTimers sla={{ ...sla, policyKey: null, policyName: null, timers: [] }} />);
    expect(screen.getByText("No SLA applies to this item.")).toBeInTheDocument();
  });
});

describe("buildCalendarRequest", () => {
  const base = { key: "uk_office", name: " UK office ", description: "", timeZone: "Europe/London", alwaysOpen: false, hours: officeHours, holidays: [] };

  it("builds working hours and holidays", () => {
    const built = buildCalendarRequest({ ...base, hours: [{ day: "Saturday", start: "22:00", end: "24:00" }], holidays: [{ date: "2027-12-25", name: " " }] });
    expect(built).toEqual({
      request: {
        key: "uk_office",
        name: "UK office",
        description: null,
        timeZone: "Europe/London",
        alwaysOpen: false,
        hours: [{ day: "Saturday", start: "22:00", end: "24:00" }],
        holidays: [{ date: "2027-12-25", name: null }],
      },
    });
  });

  it("drops hours and holidays for a 24x7 calendar", () => {
    const built = buildCalendarRequest({ ...base, alwaysOpen: true, holidays: [{ date: "2027-12-25", name: "Christmas" }] });
    expect("request" in built && built.request).toMatchObject({ alwaysOpen: true, hours: [], holidays: [] });
  });

  it("rejects bad times, overnight rows and missing hours", () => {
    expect(buildCalendarRequest({ ...base, hours: [{ day: "Monday", start: "9:00", end: "17:00" }] })).toHaveProperty("error");
    expect(buildCalendarRequest({ ...base, hours: [{ day: "Monday", start: "22:00", end: "06:00" }] })).toEqual({
      error: "Hours 1: the end must be after the start. Split overnight hours into two rows.",
    });
    expect(buildCalendarRequest({ ...base, hours: [] })).toHaveProperty("error");
    expect(buildCalendarRequest({ ...base, key: "Bad Key" })).toHaveProperty("error");
  });
});

describe("buildPolicyRequest", () => {
  const base = {
    key: "p1",
    name: "P1",
    description: "",
    typeKey: "incident",
    calendarKey: "uk_office",
    responseMinutes: "60",
    resolutionMinutes: "",
    order: "",
    isEnabled: true,
    condition: { "==": [{ var: "priority" }, 1] },
    conditionValid: true,
  };

  it("builds targets in minutes, leaving out the empty one", () => {
    expect(buildPolicyRequest(base)).toEqual({
      request: {
        key: "p1",
        name: "P1",
        description: null,
        typeKey: "incident",
        calendarKey: "uk_office",
        responseMinutes: 60,
        resolutionMinutes: null,
        condition: { "==": [{ var: "priority" }, 1] },
        isEnabled: true,
        order: 0,
      },
    });
  });

  it("needs a calendar, a target and whole positive minutes", () => {
    expect(buildPolicyRequest({ ...base, calendarKey: "" })).toEqual({ error: "Choose a calendar." });
    expect(buildPolicyRequest({ ...base, responseMinutes: "" })).toEqual({ error: "Set a response target, a resolution target or both." });
    expect(buildPolicyRequest({ ...base, responseMinutes: "1.5" })).toHaveProperty("error");
    expect(buildPolicyRequest({ ...base, resolutionMinutes: "0" })).toHaveProperty("error");
    expect(buildPolicyRequest({ ...base, conditionValid: false })).toEqual({ error: "Fix the condition first." });
  });
});

describe("CalendarForm", () => {
  it("starts with office hours and submits the edited calendar", async () => {
    const onSubmit = vi.fn();
    render(<CalendarForm submitting={false} serverErrors={{}} onSubmit={onSubmit} />);

    await userEvent.type(screen.getByLabelText("Key"), "uk_office");
    await userEvent.type(screen.getByLabelText("Name"), "UK office");
    await userEvent.clear(screen.getByLabelText("Time zone"));
    await userEvent.type(screen.getByLabelText("Time zone"), "Europe/London");
    await userEvent.clear(screen.getByLabelText("End 5"));
    await userEvent.type(screen.getByLabelText("End 5"), "16:00");
    await userEvent.click(screen.getByRole("button", { name: "Add holiday" }));
    await userEvent.type(screen.getByLabelText("Holiday date 1"), "2027-12-27");
    await userEvent.click(screen.getByRole("button", { name: "Create calendar" }));

    const request = onSubmit.mock.calls[0]?.[0];
    expect(request).toMatchObject({ key: "uk_office", name: "UK office", timeZone: "Europe/London", alwaysOpen: false, holidays: [{ date: "2027-12-27", name: null }] });
    expect(request.hours).toHaveLength(5);
    expect(request.hours[4]).toEqual({ day: "Friday", start: "09:00", end: "16:00" });
  });

  it("hides hours for a 24x7 calendar and shows problems instead of submitting", async () => {
    const onSubmit = vi.fn();
    render(<CalendarForm submitting={false} serverErrors={{ timeZone: "Unknown time zone." }} onSubmit={onSubmit} />);

    await userEvent.click(screen.getByLabelText(/24x7/));
    expect(screen.queryByLabelText("Start 1")).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Create calendar" }));

    expect(onSubmit).not.toHaveBeenCalled();
    expect(screen.getByRole("alert")).toHaveTextContent("Key must be 2-63 characters");
    expect(screen.getByRole("alert")).toHaveTextContent("timeZone: Unknown time zone.");
  });
});
