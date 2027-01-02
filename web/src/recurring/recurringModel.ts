import { weekdayName } from "@/lib/dates";
import type { Recurrence } from "@/api/queries";
import { t } from "@/i18n/i18n";

export const weekdays = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"] as const;
export type Weekday = (typeof weekdays)[number];

/** Which weekday of the month; the API has -1 for the last. */
export const weeks = [
  { value: 1, label: t("The first"), inside: t("first|weekday") },
  { value: 2, label: t("The second"), inside: t("second|weekday") },
  { value: 3, label: t("The third"), inside: t("third|weekday") },
  { value: 4, label: t("The fourth"), inside: t("fourth|weekday") },
  { value: -1, label: t("The last"), inside: t("last|weekday") },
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

const joined = (names: readonly string[]) => (names.length < 2 ? names.join("") : t("{list} and {last}", { list: names.slice(0, -1).join(", "), last: names.at(-1) ?? "" }));

/** In words, such as "Every 2 weeks on Monday and Friday at 08:00". */
export function describeRecurrence(r: Recurrence): string {
  const { every, time } = r;
  const chosen = weekdays.filter((d) => r.weekdays?.includes(d)).map(weekdayName);
  const once = every === 1;
  if (r.unit === "Day") return once ? t("Every day at {time}", { time }) : t("Every {every} days at {time}", { every, time });
  if (r.unit === "Week") {
    const days = joined(chosen);
    return once ? t("Every week on {days} at {time}", { days, time }) : t("Every {every} weeks on {days} at {time}", { every, days, time });
  }
  if (r.weekOfMonth) {
    const week = weeks.find((w) => w.value === r.weekOfMonth)?.inside ?? String(r.weekOfMonth);
    const day = chosen[0] ?? "";
    return once ? t("Every month on the {week} {day} at {time}", { week, day, time }) : t("Every {every} months on the {week} {day} at {time}", { every, week, day, time });
  }
  if (r.dayOfMonth === 31) return once ? t("Every month on the last day at {time}", { time }) : t("Every {every} months on the last day at {time}", { every, time });
  const day = r.dayOfMonth ?? "";
  return once ? t("Every month on day {day} at {time}", { day, time }) : t("Every {every} months on day {day} at {time}", { every, day, time });
}
