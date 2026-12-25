import { resolvePath } from "../dataPath";
import type { Operator } from "../evaluator";
import { deepEquals } from "../semantics";

/** Operators that compare the pending state of a record with its prior state. */
export const changeTrackingOperators: ReadonlyMap<string, Operator> = new Map<string, Operator>([
  [
    // {"changed": "path"}: true when the value at path differs from its prior value.
    // On create (no prior state) a field counts as changed when it has a non-null value.
    "changed",
    (e, a, c) => {
      const path = a.length > 0 ? e.evaluate(a[0], c) : null;
      const current = resolvePath(c.data, path);
      if (c.previous === undefined || c.previous === null) return current !== null;
      return !deepEquals(current, resolvePath(c.previous, path));
    },
  ],
  [
    // {"previous": ["path", default]}: the prior value at path, like var over the prior state.
    "previous",
    (e, a, c) => {
      const path = a.length > 0 ? e.evaluate(a[0], c) : null;
      const value = resolvePath(c.previous, path);
      if (value !== null) return structuredClone(value);
      return a.length > 1 ? e.evaluate(a[1], c) : null;
    },
  ],
]);
