import { describe, expect, it } from "vitest";
import { safeReturnPath } from "./returnPath";

describe("safeReturnPath", () => {
  it.each(["/work-items", "/work-items/new?type=incident", "/"])("keeps same-origin path %s", (path) => {
    expect(safeReturnPath(path)).toBe(path);
  });

  it.each(["https://evil.example", "//evil.example", "/\\evil.example", "javascript:alert(1)", "", 42, null, undefined])(
    "rejects %s",
    (value) => expect(safeReturnPath(value)).toBe("/"),
  );
});
