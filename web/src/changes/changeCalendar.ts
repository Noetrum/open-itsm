/** A change on the calendar: one with both ends of its planned window set. */
export type CalendarChange = { id: string; start: Date; end: Date };

/** Midnight (local time) on the Monday of `date`'s week. */
export function startOfWeek(date: Date): Date {
  const day = new Date(date.getFullYear(), date.getMonth(), date.getDate());
  const sinceMonday = (day.getDay() + 6) % 7;
  return addDays(day, -sinceMonday);
}

/** Calendar days, not 24-hour steps, so daylight saving changes don't shift midnight. */
export function addDays(date: Date, days: number): Date {
  return new Date(date.getFullYear(), date.getMonth(), date.getDate() + days);
}

export function daysFrom(start: Date, count: number): Date[] {
  return Array.from({ length: count }, (_, i) => addDays(start, i));
}

/** Changes whose planned window overlaps [from, to). The API applies the reader's row-level access as usual. */
export function calendarFilter(from: Date, to: Date): string {
  return JSON.stringify({
    and: [
      { "==": [{ var: "coreTypeKey" }, "change"] },
      { "<": [{ var: "plannedStartAt" }, to.toISOString()] },
      { ">": [{ var: "plannedEndAt" }, from.toISOString()] },
    ],
  });
}

/** Changes under way at some point on `day`, earliest start first. */
export function changesOn<T extends CalendarChange>(changes: readonly T[], day: Date): T[] {
  const next = addDays(day, 1);
  return changes.filter((c) => c.start < next && c.end > day).sort((a, b) => a.start.getTime() - b.start.getTime() || a.id.localeCompare(b.id));
}

/** For each change, how many others' windows overlap its own: candidates for a scheduling conflict. */
export function overlapCounts(changes: readonly CalendarChange[]): Map<string, number> {
  const counts = new Map(changes.map((c) => [c.id, 0]));
  for (let i = 0; i < changes.length; i++) {
    for (let j = i + 1; j < changes.length; j++) {
      const [a, b] = [changes[i], changes[j]];
      if (a.start < b.end && b.start < a.end) {
        counts.set(a.id, (counts.get(a.id) ?? 0) + 1);
        counts.set(b.id, (counts.get(b.id) ?? 0) + 1);
      }
    }
  }
  return counts;
}

/** Whether the window began before `day` or runs past it, for "continues" labels. */
export function spans(change: CalendarChange, day: Date): { fromEarlier: boolean; intoLater: boolean } {
  return { fromEarlier: change.start < day, intoLater: change.end > addDays(day, 1) };
}

export const riskLabels: Record<number, string> = { 1: "High", 2: "Medium", 3: "Low" };
