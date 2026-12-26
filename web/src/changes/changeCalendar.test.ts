import { describe, expect, it } from "vitest";
import { addDays, calendarFilter, changesOn, overlapCounts, spans, startOfWeek } from "@/changes/changeCalendar";

const at = (day: number, hour: number) => new Date(2027, 0, day, hour);
const change = (id: string, start: Date, end: Date) => ({ id, start, end });

describe("change calendar", () => {
  it("starts weeks on Monday at local midnight", () => {
    // 2027-01-03 is a Sunday; 2027-01-04 a Monday.
    expect(startOfWeek(at(3, 15))).toEqual(new Date(2026, 11, 28));
    expect(startOfWeek(at(4, 0))).toEqual(new Date(2027, 0, 4));
    expect(addDays(new Date(2027, 0, 30), 3)).toEqual(new Date(2027, 1, 2));
  });

  it("asks for changes overlapping the range", () => {
    const filter = JSON.parse(calendarFilter(at(4, 0), at(11, 0)));
    expect(filter.and).toEqual([
      { "==": [{ var: "coreTypeKey" }, "change"] },
      { "<": [{ var: "plannedStartAt" }, at(11, 0).toISOString()] },
      { ">": [{ var: "plannedEndAt" }, at(4, 0).toISOString()] },
    ]);
  });

  it("puts a change on every day its window touches, earliest first", () => {
    const overnight = change("b", at(4, 22), at(5, 2));
    const morning = change("a", at(5, 8), at(5, 9));
    const endsAtMidnight = change("c", at(3, 20), at(4, 0));
    expect(changesOn([morning, overnight, endsAtMidnight], at(4, 0)).map((c) => c.id)).toEqual(["b"]);
    expect(changesOn([morning, overnight, endsAtMidnight], at(5, 0)).map((c) => c.id)).toEqual(["b", "a"]);
    expect(spans(overnight, at(4, 0))).toEqual({ fromEarlier: false, intoLater: true });
    expect(spans(overnight, at(5, 0))).toEqual({ fromEarlier: true, intoLater: false });
  });

  it("counts overlapping windows, not ones that only touch", () => {
    const counts = overlapCounts([change("a", at(4, 8), at(4, 12)), change("b", at(4, 11), at(4, 13)), change("c", at(4, 13), at(4, 14)), change("d", at(4, 9), at(4, 10))]);
    expect(Object.fromEntries(counts)).toEqual({ a: 2, b: 1, c: 0, d: 1 });
  });
});
