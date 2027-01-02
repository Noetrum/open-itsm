import type { Schemas } from "@/api/client";
import type { SlaCalendarRequest, SlaPolicyRequest, SlaTimer } from "@/api/queries";
import type { Condition } from "@/automation/ConditionBuilder";
import { t } from "@/i18n/i18n";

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

const kindNames: Readonly<Record<string, string>> = { Response: t("Response|SLA"), Resolution: t("Resolution|SLA") };

/** What a timer measures. Unknown kinds (the list may grow) are shown by their key. */
export const kindName = (kind: string): string => kindNames[kind] ?? kind;

/** How a timer is doing, in a word. Unknown statuses (the list may grow) are shown as they are. */
export function timerState(timer: Pick<SlaTimer, "status" | "isBreached">): { label: string; tone: "ok" | "warn" | "bad" | "done" } {
  if (timer.isBreached) return { label: timer.status === "Met" ? t("Met late") : t("Breached"), tone: "bad" };
  switch (timer.status) {
    case "Met":
      return { label: t("Met"), tone: "done" };
    case "Paused":
      return { label: t("Paused"), tone: "warn" };
    case "Running":
      return { label: t("On track"), tone: "ok" };
    default:
      return { label: String(timer.status), tone: "ok" };
  }
}

/**
 * The one timer worth showing where there's only room for one: a target already missed and still not met, then the
 * one due next, then a paused one. Once every target is met, one met late if there is any.
 */
export function timerToWatch(timers: readonly SlaTimer[]): SlaTimer | undefined {
  const rank = (t: SlaTimer) => (t.status === "Met" ? 3 : t.isBreached ? 0 : t.status === "Paused" ? 2 : 1);
  const open = timers.filter((t) => t.status !== "Met");
  if (open.length === 0) return timers.find((t) => t.isBreached) ?? timers.at(-1);
  return open.toSorted((a, b) => rank(a) - rank(b) || (a.dueAt ?? "").localeCompare(b.dueAt ?? "") || a.remainingMinutes - b.remainingMinutes)[0];
}

/** The share of the target after which a running timer is shown as close. */
const closeShare = 0.75;

/** A timer in a few words, e.g. "Response: 15m left". */
export function timerSummary(timer: SlaTimer): { label: string; tone: "ok" | "warn" | "bad" | "done" } {
  const { label, tone } = timerState(timer);
  if (timer.status === "Met") return { label, tone };
  const values = { timer: kindName(timer.kind), time: formatMinutes(timer.remainingMinutes) };
  if (timer.isBreached) return { label: t("{timer}: over by {time}", values), tone };
  const left = t("{timer}: {time} left", values);
  if (timer.status === "Paused") return { label: t("{time}, paused", { time: left }), tone: "done" };
  return { label: left, tone: timer.elapsedMinutes >= timer.targetMinutes * closeShare ? "warn" : tone };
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
  if (!keyPattern.test(state.key)) return { error: t("Key must be 2-63 characters: lowercase letters, digits and underscores, starting with a letter.") };
  if (state.name.trim() === "") return { error: t("Name is required.") };
  if (state.timeZone.trim() === "") return { error: t("Time zone is required, e.g. Europe/London.") };
  const base = { key: state.key, name: state.name.trim(), description: state.description.trim() === "" ? null : state.description.trim(), timeZone: state.timeZone.trim() };
  if (state.alwaysOpen) return { request: { ...base, alwaysOpen: true, hours: [], holidays: [] } };

  if (state.hours.length === 0) return { error: t("Add working hours, or make the calendar 24x7.") };
  for (const [i, row] of state.hours.entries()) {
    const endOk = row.end === "24:00" || timePattern.test(row.end);
    if (!timePattern.test(row.start) || !endOk) return { error: t("Hours {n}: times are HH:mm, from 00:00 to 24:00.", { n: i + 1 }) };
    if (row.end !== "24:00" && row.end <= row.start) return { error: t("Hours {n}: the end must be after the start. Split overnight hours into two rows.", { n: i + 1 }) };
  }
  for (const [i, row] of state.holidays.entries()) {
    if (!/^\d{4}-\d{2}-\d{2}$/.test(row.date)) return { error: t("Holiday {n}: choose a date.", { n: i + 1 }) };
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
  if (!keyPattern.test(state.key)) return { error: t("Key must be 2-63 characters: lowercase letters, digits and underscores, starting with a letter.") };
  if (state.name.trim() === "") return { error: t("Name is required.") };
  if (state.typeKey.trim() === "") return { error: t("Type is required.") };
  if (state.calendarKey === "") return { error: t("Choose a calendar.") };
  const responseMinutes = parseTarget(state.responseMinutes);
  const resolutionMinutes = parseTarget(state.resolutionMinutes);
  if (responseMinutes === undefined || resolutionMinutes === undefined) return { error: t("Targets are whole numbers of business minutes.") };
  if (responseMinutes === null && resolutionMinutes === null) return { error: t("Set a response target, a resolution target or both.") };
  if (!state.conditionValid) return { error: t("Fix the condition first.") };
  const order = state.order.trim() === "" ? 0 : Number(state.order);
  if (!Number.isInteger(order)) return { error: t("Order must be a whole number.") };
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
