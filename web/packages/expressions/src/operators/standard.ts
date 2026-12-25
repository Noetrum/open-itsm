import { resolvePath } from "../dataPath";
import { forItem, type EvaluationContext, type JsonLogicEvaluator, type Operator } from "../evaluator";
import { compare, fromNumber, isTruthy, looseEquals, strictEquals, toNumber, toText } from "../semantics";

type Args = readonly unknown[];
type E = JsonLogicEvaluator;
type C = EvaluationContext;

const argRaw = (a: Args, i: number): unknown => (i < a.length ? a[i] : null);
const arg = (e: E, a: Args, i: number, c: C): unknown => (i < a.length ? e.evaluate(a[i], c) : null);
const num = (e: E, a: Args, i: number, c: C): number => toNumber(arg(e, a, i, c));
const all = (e: E, a: Args, c: C): unknown[] => a.map((x) => e.evaluate(x, c));
const items = (e: E, a: Args, c: C): unknown[] => {
  const value = arg(e, a, 0, c);
  return Array.isArray(value) ? value : [];
};

/** .NET's saturating double-to-int conversion: NaN becomes 0, out-of-range values clamp. */
function toInt(value: number): number {
  if (Number.isNaN(value)) return 0;
  return Math.max(-2147483648, Math.min(2147483647, Math.trunc(value)));
}

function missing(e: E, a: Args, c: C): unknown[] {
  let keys = all(e, a, c);
  if (keys.length > 0 && Array.isArray(keys[0])) keys = keys[0] as unknown[];
  return keys.filter((key) => {
    const value = resolvePath(c.data, key);
    return value === null || value === "";
  });
}

function between(e: E, a: Args, c: C, inclusive: boolean): boolean {
  const values = all(e, a, c);
  if (values.length < 2) return false;
  for (let i = 0; i < Math.min(values.length, 3) - 1; i++) {
    const cmp = compare(values[i], values[i + 1]);
    if (cmp === null || (inclusive ? cmp > 0 : cmp >= 0)) return false;
  }
  return true;
}

function ifThenElse(e: E, a: Args, c: C): unknown {
  let i = 0;
  for (; i < a.length - 1; i += 2) {
    if (e.isTruthy(a[i], c)) return e.evaluate(a[i + 1], c);
  }
  return i === a.length - 1 ? e.evaluate(a[i], c) : null;
}

function minMax(e: E, a: Args, c: C, pick: (x: number, y: number) => number): unknown {
  const numbers = all(e, a, c).map(toNumber);
  return numbers.length === 0 ? null : fromNumber(numbers.reduce((x, y) => pick(x, y)));
}

function substr(e: E, a: Args, c: C): string {
  const text = toText(arg(e, a, 0, c));
  let start = toInt(num(e, a, 1, c));
  if (start < 0) start = Math.max(0, text.length + start);
  start = Math.min(start, text.length);
  const remaining = text.length - start;
  if (a.length < 3) return text.slice(start);

  let length = toInt(num(e, a, 2, c));
  length = length < 0 ? Math.max(0, remaining + length) : Math.min(length, remaining);
  return text.substring(start, start + length);
}

/** The operators defined by the JSON Logic specification (excluding `log`). */
export const standardOperators: ReadonlyMap<string, Operator> = new Map<string, Operator>([
  // Data access
  [
    "var",
    (e, a, c) => {
      const value = resolvePath(c.data, arg(e, a, 0, c));
      return value === null ? arg(e, a, 1, c) : structuredClone(value);
    },
  ],
  ["missing", missing],
  [
    "missing_some",
    (e, a, c) => {
      const need = num(e, a, 0, c);
      const value = arg(e, a, 1, c);
      const keys = Array.isArray(value) ? value : [];
      const absent = missing(e, [keys], c);
      return keys.length - absent.length >= need ? [] : absent;
    },
  ],
  // Logic
  ["if", ifThenElse],
  ["?:", ifThenElse],
  ["==", (e, a, c) => looseEquals(arg(e, a, 0, c), arg(e, a, 1, c))],
  ["!=", (e, a, c) => !looseEquals(arg(e, a, 0, c), arg(e, a, 1, c))],
  ["===", (e, a, c) => strictEquals(arg(e, a, 0, c), arg(e, a, 1, c))],
  ["!==", (e, a, c) => !strictEquals(arg(e, a, 0, c), arg(e, a, 1, c))],
  ["!", (e, a, c) => !isTruthy(arg(e, a, 0, c))],
  ["!!", (e, a, c) => isTruthy(arg(e, a, 0, c))],
  [
    "and",
    (e, a, c) => {
      let current: unknown = null;
      for (const x of a) {
        current = e.evaluate(x, c);
        if (!isTruthy(current)) return current;
      }
      return current;
    },
  ],
  [
    "or",
    (e, a, c) => {
      let current: unknown = null;
      for (const x of a) {
        current = e.evaluate(x, c);
        if (isTruthy(current)) return current;
      }
      return current;
    },
  ],
  // Comparison (the three-argument forms of < and <= test "between")
  [">", (e, a, c) => (compare(arg(e, a, 0, c), arg(e, a, 1, c)) ?? 0) > 0],
  [">=", (e, a, c) => (compare(arg(e, a, 0, c), arg(e, a, 1, c)) ?? -1) >= 0],
  ["<", (e, a, c) => between(e, a, c, false)],
  ["<=", (e, a, c) => between(e, a, c, true)],
  // Arithmetic
  ["max", (e, a, c) => minMax(e, a, c, Math.max)],
  ["min", (e, a, c) => minMax(e, a, c, Math.min)],
  ["+", (e, a, c) => fromNumber(all(e, a, c).reduce<number>((sum, x) => sum + toNumber(x), 0))],
  ["*", (e, a, c) => fromNumber(all(e, a, c).reduce<number>((product, x) => product * toNumber(x), 1))],
  ["-", (e, a, c) => fromNumber(a.length === 1 ? -num(e, a, 0, c) : num(e, a, 0, c) - num(e, a, 1, c))],
  ["/", (e, a, c) => fromNumber(num(e, a, 0, c) / num(e, a, 1, c))],
  ["%", (e, a, c) => fromNumber(num(e, a, 0, c) % num(e, a, 1, c))],
  // Arrays
  ["map", (e, a, c) => items(e, a, c).map((item) => e.evaluate(argRaw(a, 1), forItem(item)))],
  ["filter", (e, a, c) => items(e, a, c).filter((item) => e.isTruthy(argRaw(a, 1), forItem(item)))],
  [
    "reduce",
    (e, a, c) => {
      let accumulator = arg(e, a, 2, c);
      for (const item of items(e, a, c)) {
        accumulator = e.evaluate(argRaw(a, 1), forItem({ current: item, accumulator }));
      }
      return accumulator;
    },
  ],
  [
    "all",
    (e, a, c) => {
      const list = items(e, a, c);
      return list.length > 0 && list.every((item) => e.isTruthy(argRaw(a, 1), forItem(item)));
    },
  ],
  ["some", (e, a, c) => items(e, a, c).some((item) => e.isTruthy(argRaw(a, 1), forItem(item)))],
  ["none", (e, a, c) => !items(e, a, c).some((item) => e.isTruthy(argRaw(a, 1), forItem(item)))],
  ["merge", (e, a, c) => all(e, a, c).flatMap((value) => (Array.isArray(value) ? value : [value]))],
  [
    "in",
    (e, a, c) => {
      const needle = arg(e, a, 0, c);
      const haystack = arg(e, a, 1, c);
      if (Array.isArray(haystack)) return haystack.some((item) => strictEquals(item, needle));
      if (typeof haystack === "string") return haystack.includes(toText(needle));
      return false;
    },
  ],
  // Strings
  ["cat", (e, a, c) => all(e, a, c).map(toText).join("")],
  ["substr", substr],
]);
