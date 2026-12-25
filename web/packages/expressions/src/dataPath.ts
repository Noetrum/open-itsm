import { formatNumber, kindOf, toNumber, toText } from "./semantics";

/** Resolves JSON Logic `var` paths such as `"ext.severity"` or `"items.0.name"`. Missing segments yield `null`. */
export function resolvePath(data: unknown, path: unknown): unknown {
  const kind = kindOf(path);
  const text = kind === "null" ? "" : kind === "number" ? formatNumber(toNumber(path)) : toText(path);
  return resolve(data, text);
}

function resolve(data: unknown, path: string): unknown {
  if (path.length === 0) return data ?? null;

  let current: unknown = data;
  for (const segment of path.split(".")) {
    const kind = kindOf(current);
    if (kind === "object") {
      const obj = current as Record<string, unknown>;
      // Own properties only, so paths like "constructor" or "__proto__" never reach the prototype.
      current = Object.hasOwn(obj, segment) ? obj[segment] : null;
    } else if (kind === "array" && /^\d+$/.test(segment)) {
      const items = current as unknown[];
      const index = Number(segment);
      current = index < items.length ? items[index] : null;
    } else {
      current = null;
    }

    if (current === null || current === undefined) return null;
  }

  return current;
}
