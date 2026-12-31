import { expect, it } from "vitest";
import { formatDate, formatRelative } from "./dates";

it("says how long ago, until a date says more", () => {
  const now = Date.parse("2026-12-30T12:00:00Z");
  const at = (iso: string) => formatRelative(iso, now);
  expect([at("2026-12-30T11:59:40Z"), at("2026-12-30T11:55:00Z"), at("2026-12-30T09:30:00Z"), at("2026-12-29T11:00:00Z")]).toEqual(["now", "5 minutes ago", "2 hours ago", "yesterday"]);
  expect(at("2026-12-30T13:00:00Z")).toBe("in 1 hour");
  expect(at("2026-12-20T12:00:00Z")).toBe(formatDate("2026-12-20T12:00:00Z"));
});
