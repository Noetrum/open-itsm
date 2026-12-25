import { createDefaultEvaluator } from "@noetrum/expressions";
import { describe, expect, it } from "vitest";
import { stateFilter } from "./filters";

describe("stateFilter", () => {
  it("is absent for all states", () => expect(stateFilter("")).toBeUndefined());

  it("is a JSON Logic condition on stateCategory", () => {
    const filter = JSON.parse(stateFilter("Active") ?? "null");
    const evaluator = createDefaultEvaluator();
    expect(evaluator.isTruthy(filter, { data: { stateCategory: "Active" } })).toBe(true);
    expect(evaluator.isTruthy(filter, { data: { stateCategory: "Closed" } })).toBe(false);
  });
});
