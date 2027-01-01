import type { Recurrence } from "@/api/queries";

export const weekdays = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"] as const;
export type Weekday = (typeof weekdays)[number];

/** Which weekday of the month; the API has -1 for the last. */
export const weeks = [
  { value: 1, label: "first" },
  { value: 2, label: "second" },
  { value: 3, label: "third" },
  { value: 4, label: "fourth" },
  { value: -1, label: "last" },
] as const;

const pad = (n: number) => String(n).padStart(2, "0");

/** Every Monday at eight, from today, by this device's clock. */
export function defaultRecurrence(timeZone: string, now = new Date()): Recurrence {
  return {
    unit: "Week",
    every: 1,
    time: "08:00",
    timeZone,
    startsOn: `${now.getFullYear()}-${pad(now.getMonth() + 1)}-${pad(now.getDate())}`,
    endsOn: null,
    weekdays: ["Monday"],
    dayOfMonth: null,
    weekOfMonth: null,
  };
}

/** Changes the unit, with something chosen for what that unit needs and nothing for what it doesn't. */
export function withUnit(r: Recurrence, unit: Recurrence["unit"]): Recurrence {
  return { ...r, unit, weekdays: unit === "Week" ? ["Monday"] : [], dayOfMonth: unit === "Month" ? 1 : null, weekOfMonth: null };
}

const joined = (names: readonly string[]) => (names.length < 2 ? names.join("") : `${names.slice(0, -1).join(", ")} and ${names.at(-1)}`);

/** In words, such as "Every 2 weeks on Monday and Friday at 08:00". */
export function describeRecurrence(r: Recurrence): string {
  const unit = r.unit.toLowerCase();
  const every = r.every === 1 ? `Every ${unit}` : `Every ${r.every} ${unit}s`;
  const chosen = weekdays.filter((d) => r.weekdays?.includes(d));
  let on = "";
  if (r.unit === "Week") on = ` on ${joined(chosen)}`;
  else if (r.unit === "Month" && r.weekOfMonth) on = ` on the ${weeks.find((w) => w.value === r.weekOfMonth)?.label ?? r.weekOfMonth} ${chosen[0] ?? ""}`;
  else if (r.unit === "Month") on = r.dayOfMonth === 31 ? " on the last day" : ` on day ${r.dayOfMonth}`;
  return `${every}${on} at ${r.time}`;
}
