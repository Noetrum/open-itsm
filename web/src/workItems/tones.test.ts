import { describe, expect, it } from "vitest";
import { ciStatusTone, priorityTone, severityTone, statusTone } from "./tones";

describe("tones", () => {
  it("colors statuses by state category, so custom statuses get colors too", () => {
    expect(["New", "Active", "Pending", "Resolved", "Closed", "Future"].map(statusTone)).toEqual(["info", "accent", "warning", "success", "neutral", "neutral"]);
  });

  it("colors configuration items by whether they're in use", () => {
    expect(["Active", "Inactive", "Retired", "Future"].map(ciStatusTone)).toEqual(["success", "warning", "neutral", "neutral"]);
  });

  it("makes the most urgent priorities and severities the loudest, and unknown values neutral", () => {
    expect([1, 2, 3, 4, 5, 9].map(priorityTone)).toEqual(["danger", "caution", "warning", "info", "neutral", "neutral"]);
    expect([1, 2, 3, 4, 0].map(severityTone)).toEqual(["danger", "caution", "warning", "info", "neutral"]);
  });
});
