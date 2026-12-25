/**
 * JavaScript-compatible value semantics (truthiness, coercion, equality, ordering) as defined by
 * JSON Logic. This mirrors `Noetrum.Expressions.JsonSemantics` in C#; where JavaScript and the C#
 * implementation differ (number parsing and formatting), the C# behavior wins because the server is
 * authoritative. The shared vectors in `spec/expressions` enforce agreement.
 */

/** Any JSON value. `undefined` is accepted on input and treated like `null`. */
export type Json = null | boolean | number | string | Json[] | { [key: string]: Json };

export type Kind = "null" | "boolean" | "number" | "string" | "array" | "object";

export function kindOf(value: unknown): Kind {
  if (value === null || value === undefined) return "null";
  if (Array.isArray(value)) return "array";
  switch (typeof value) {
    case "boolean":
      return "boolean";
    case "number":
      return "number";
    case "string":
      return "string";
    default:
      return "object";
  }
}

export function isTruthy(value: unknown): boolean {
  switch (kindOf(value)) {
    case "null":
      return false;
    case "boolean":
      return value as boolean;
    case "number":
      return (value as number) !== 0 && !Number.isNaN(value);
    case "string":
      return (value as string).length > 0;
    // JSON Logic deviates from JavaScript here: an empty array is falsy.
    case "array":
      return (value as unknown[]).length > 0;
    default:
      return true;
  }
}

// What .NET's double.TryParse(NumberStyles.Float, InvariantCulture) accepts: decimal notation only
// (no hex, no binary), plus the invariant culture's Infinity and NaN symbols.
const decimalPattern = /^[+-]?(\d+\.?\d*|\.\d+)([eE][+-]?\d+)?$/;

function parseNumber(text: string): number {
  const s = text.trim();
  if (s.length === 0) return 0;
  if (decimalPattern.test(s)) return Number(s);
  if (s === "Infinity" || s === "+Infinity") return Infinity;
  if (s === "-Infinity") return -Infinity;
  return NaN;
}

export function toNumber(value: unknown): number {
  switch (kindOf(value)) {
    case "null":
      return 0;
    case "boolean":
      return value ? 1 : 0;
    case "number":
      return value as number;
    case "string":
      return parseNumber(value as string);
    case "array": {
      const items = value as unknown[];
      if (items.length === 0) return 0;
      if (items.length === 1) return toNumber(items[0]);
      return NaN;
    }
    default:
      return NaN;
  }
}

/**
 * Formats like .NET's shortest round-trip `double.ToString("R")`: fixed notation when the decimal
 * exponent is between -4 and 16, otherwise scientific (`1E+17`, `1E-05`). JavaScript switches at
 * different thresholds (1e21 and 1e-7), so its own formatting can't be used directly.
 */
export function formatNumber(value: number): string {
  if (Number.isNaN(value)) return "NaN";
  if (value === Infinity) return "Infinity";
  if (value === -Infinity) return "-Infinity";
  if (value === 0) return "0";

  // toExponential() gives the shortest round-trip digits and an exact exponent (log10 can be off by one).
  const [mantissa, exp] = value.toExponential().split("e");
  const exponent = Number(exp);
  if (exponent >= -4 && exponent <= 16) return String(value);

  const digits = String(Math.abs(exponent)).padStart(2, "0");
  return `${mantissa}E${exponent < 0 ? "-" : "+"}${digits}`;
}

export function toText(value: unknown): string {
  switch (kindOf(value)) {
    case "null":
      return "";
    case "boolean":
      return value ? "true" : "false";
    case "number":
      return formatNumber(value as number);
    case "string":
      return value as string;
    case "array":
      return (value as unknown[]).map(toText).join(",");
    default:
      return "[object Object]";
  }
}

/** A JSON number, or `null` when the value isn't representable in JSON (NaN, ±Infinity). */
export function fromNumber(value: number): number | null {
  return Number.isFinite(value) ? value : null;
}

const isComposite = (kind: Kind) => kind === "array" || kind === "object";

/** JavaScript `==`. */
export function looseEquals(a: unknown, b: unknown): boolean {
  const ka = kindOf(a);
  const kb = kindOf(b);

  if (ka === "null" || kb === "null") return ka === kb;

  if (ka === "boolean" || kb === "boolean") {
    // A boolean operand is converted to a number, then compared again.
    return looseEquals(ka === "boolean" ? toNumber(a) : a, kb === "boolean" ? toNumber(b) : b);
  }

  if (ka === kb) {
    if (ka === "number" || ka === "string") return a === b;
    // Evaluation always produces fresh arrays and objects, so two of them are never the same reference.
    return false;
  }

  if (isComposite(ka) || isComposite(kb)) {
    return looseEquals(isComposite(ka) ? toText(a) : a, isComposite(kb) ? toText(b) : b);
  }

  // Remaining case: number vs string.
  return toNumber(a) === toNumber(b);
}

/** JavaScript `===`. */
export function strictEquals(a: unknown, b: unknown): boolean {
  const ka = kindOf(a);
  if (ka !== kindOf(b)) return false;
  switch (ka) {
    case "null":
      return true;
    case "boolean":
    case "number":
    case "string":
      return a === b;
    default:
      return false;
  }
}

/**
 * JavaScript relational comparison. Returns `null` when the operands aren't comparable (any NaN),
 * in which case every relational operator yields `false`.
 */
export function compare(a: unknown, b: unknown): number | null {
  const pa = isComposite(kindOf(a)) ? toText(a) : a;
  const pb = isComposite(kindOf(b)) ? toText(b) : b;

  if (typeof pa === "string" && typeof pb === "string") {
    // UTF-16 code unit order, like .NET's string.CompareOrdinal.
    return pa < pb ? -1 : pa > pb ? 1 : 0;
  }

  const na = toNumber(pa);
  const nb = toNumber(pb);
  if (Number.isNaN(na) || Number.isNaN(nb)) return null;
  return na < nb ? -1 : na > nb ? 1 : 0;
}

/** Structural equality: numbers compare numerically, objects ignore key order. */
export function deepEquals(a: unknown, b: unknown): boolean {
  const ka = kindOf(a);
  if (ka !== kindOf(b)) return false;

  if (ka === "array") {
    const xa = a as unknown[];
    const xb = b as unknown[];
    return xa.length === xb.length && xa.every((item, i) => deepEquals(item, xb[i]));
  }

  if (ka === "object") {
    const oa = a as Record<string, unknown>;
    const ob = b as Record<string, unknown>;
    const keys = Object.keys(oa);
    return (
      keys.length === Object.keys(ob).length &&
      keys.every((key) => Object.hasOwn(ob, key) && deepEquals(oa[key], ob[key]))
    );
  }

  if (ka === "null") return true;
  return a === b;
}
