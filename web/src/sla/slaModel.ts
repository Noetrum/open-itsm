import type { Schemas } from "@/api/client";
import type { SlaCalendarRequest, SlaPolicyRequest, SlaTimer } from "@/api/queries";
import type { Condition } from "@/automation/ConditionBuilder";

// Matches the server: 2-63 characters.
const keyPattern = /^[a-z][a-z0-9_]{1,62}$/;
const timePattern = /^([01]\d|2[0-3]):[0-5]\d$/;

export const days = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"] as const satisfies readonly Schemas["DayOfWeek"][];

export interface HoursRow {
  day: Schemas["DayOfWeek"];
  start: string;
  end: string;
}

export interface HolidayRow {
  date: string;
  name: string;
}

/** Monday to Friday, 09:00-17:00: the usual starting point. */
export const officeHours: HoursRow[] = days.slice(0, 5).map((day) => ({ day, start: "09:00", end: "17:00" }));

/** Business minutes as hours and minutes, e.g. 90 → "1h 30m". Negative values are shown by their size. */
export function formatMinutes(minutes: number): string {
  const total = Math.abs(Math.trunc(minutes));
  const hours = Math.floor(total / 60);
  const rest = total % 60;
  if (hours === 0) return `${rest}m`;
  return rest === 0 ? `${hours}h` : `${hours}h ${rest}m`;
}

/** How a timer is doing, in a word. Unknown statuses (the list may grow) are shown as they are. */
export function timerState(timer: Pick<SlaTimer, "status" | "isBreached">): { label: string; tone: "ok" | "warn" | "bad" | "done" } {
  if (timer.isBreached) return { label: timer.status === "Met" ? "Met late" : "Breached", tone: "bad" };
  switch (timer.status) {
    case "Met":
      return { label: "Met", tone: "done" };
    case "Paused":
      return { label: "Paused", tone: "warn" };
    case "Running":
      return { label: "On track", tone: "ok" };
    default:
      return { label: String(timer.status), tone: "ok" };
  }
}

/** The calendar's request, or the first problem that stops it being sent. The server validates again. */
export function buildCalendarRequest(state: {
  key: string;
  name: string;
  description: string;
  timeZone: string;
  alwaysOpen: boolean;
  hours: readonly HoursRow[];
  holidays: readonly HolidayRow[];
}): { request: SlaCalendarRequest } | { error: string } {
  if (!keyPattern.test(state.key)) return { error: "Key must be 2-63 characters: lowercase letters, digits and underscores, starting with a letter." };
  if (state.name.trim() === "") return { error: "Name is required." };
  if (state.timeZone.trim() === "") return { error: "Time zone is required, e.g. Europe/London." };
  const base = { key: state.key, name: state.name.trim(), description: state.description.trim() === "" ? null : state.description.trim(), timeZone: state.timeZone.trim() };
  if (state.alwaysOpen) return { request: { ...base, alwaysOpen: true, hours: [], holidays: [] } };

  if (state.hours.length === 0) return { error: "Add working hours, or make the calendar 24x7." };
  for (const [i, row] of state.hours.entries()) {
    const endOk = row.end === "24:00" || timePattern.test(row.end);
    if (!timePattern.test(row.start) || !endOk) return { error: `Hours ${i + 1}: times are HH:mm, from 00:00 to 24:00.` };
    if (row.end !== "24:00" && row.end <= row.start) return { error: `Hours ${i + 1}: the end must be after the start. Split overnight hours into two rows.` };
  }
  for (const [i, row] of state.holidays.entries()) {
    if (!/^\d{4}-\d{2}-\d{2}$/.test(row.date)) return { error: `Holiday ${i + 1}: choose a date.` };
  }
  return {
    request: {
      ...base,
      alwaysOpen: false,
      hours: state.hours.map((h) => ({ day: h.day, start: h.start, end: h.end })),
      holidays: state.holidays.map((h) => ({ date: h.date, name: h.name.trim() === "" ? null : h.name.trim() })),
    },
  };
}

/** Parses an optional target in minutes; undefined means invalid. */
function parseTarget(text: string): number | null | undefined {
  if (text.trim() === "") return null;
  const value = Number(text);
  return Number.isInteger(value) && value > 0 ? value : undefined;
}

/** The policy's request, or the first problem that stops it being sent. The server validates again. */
export function buildPolicyRequest(state: {
  key: string;
  name: string;
  description: string;
  typeKey: string;
  calendarKey: string;
  responseMinutes: string;
  resolutionMinutes: string;
  order: string;
  isEnabled: boolean;
  condition: Condition;
  conditionValid: boolean;
}): { request: SlaPolicyRequest } | { error: string } {
  if (!keyPattern.test(state.key)) return { error: "Key must be 2-63 characters: lowercase letters, digits and underscores, starting with a letter." };
  if (state.name.trim() === "") return { error: "Name is required." };
  if (state.typeKey.trim() === "") return { error: "Type is required." };
  if (state.calendarKey === "") return { error: "Choose a calendar." };
  const responseMinutes = parseTarget(state.responseMinutes);
  const resolutionMinutes = parseTarget(state.resolutionMinutes);
  if (responseMinutes === undefined || resolutionMinutes === undefined) return { error: "Targets are whole numbers of business minutes." };
  if (responseMinutes === null && resolutionMinutes === null) return { error: "Set a response target, a resolution target or both." };
  if (!state.conditionValid) return { error: "Fix the condition first." };
  const order = state.order.trim() === "" ? 0 : Number(state.order);
  if (!Number.isInteger(order)) return { error: "Order must be a whole number." };
  return {
    request: {
      key: state.key,
      name: state.name.trim(),
      description: state.description.trim() === "" ? null : state.description.trim(),
      typeKey: state.typeKey.trim(),
      calendarKey: state.calendarKey,
      responseMinutes,
      resolutionMinutes,
      condition: state.condition as Schemas["JsonObject"] | null,
      isEnabled: state.isEnabled,
      order,
    },
  };
}
