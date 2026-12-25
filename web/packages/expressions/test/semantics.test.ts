import { describe, expect, it } from "vitest";
import { createDefaultEvaluator, formatNumber, JsonLogicError, resolvePath, toNumber } from "../src";

describe("number formatting matches .NET round-trip output", () => {
  it.each([
    [0, "0"],
    [1.5, "1.5"],
    [-42, "-42"],
    [123456789012345, "123456789012345"],
    [1e15, "1000000000000000"],
    [9.9e16, "99000000000000000"],
    [1e17, "1E+17"],
    [1e21, "1E+21"],
    [-1e-7, "-1E-07"],
    [0.000099999, "9.9999E-05"],
    [1.5e300, "1.5E+300"],
    [1.2345678901234568e17, "1.2345678901234568E+17"],
    [0.0001, "0.0001"],
    [0.00001, "1E-05"],
    [NaN, "NaN"],
  ])("%d", (value, expected) => expect(formatNumber(value)).toBe(expected));
});

describe("number parsing matches .NET invariant parsing", () => {
  it.each([
    ["  12 ", 12],
    ["1e3", 1000],
    [".5", 0.5],
    ["", 0],
    ["0x10", NaN],
    ["0b1", NaN],
    ["1_000", NaN],
    ["Infinity", Infinity],
    ["-Infinity", -Infinity],
    ["+5", 5],
    ["1,000", NaN],
  ])("%s", (text, expected) => expect(toNumber(text)).toBe(expected));
});

describe("evaluator", () => {
  const evaluator = createDefaultEvaluator();

  it("rejects unknown operators", () => {
    expect(() => evaluator.evaluate({ eval: "alert(1)" }, { data: {} })).toThrow(JsonLogicError);
  });

  it("lists unknown operators anywhere in a rule", () => {
    expect(evaluator.findUnknownOperators({ and: [{ "==": [1, 1] }, { foo: [{ bar: 1 }] }] })).toEqual(["bar", "foo"]);
  });

  it("never reads inherited properties", () => {
    expect(resolvePath({}, "constructor")).toBeNull();
    expect(resolvePath({}, "__proto__")).toBeNull();
    expect(evaluator.evaluate({ var: "toString" }, { data: {} })).toBeNull();
  });

  it("does not let results alias the input data", () => {
    const data = { tags: ["a"] };
    const result = evaluator.evaluate({ var: "tags" }, { data }) as string[];
    result.push("b");
    expect(data.tags).toEqual(["a"]);
  });
});
