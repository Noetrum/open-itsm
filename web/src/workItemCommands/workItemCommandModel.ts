import { ApiError } from "@/api/client";
import { fieldErrors } from "@/api/problems";

/** Server limits (WorkItemCommand.*). */
export const workItemCommandLimits = { name: 100, patch: 4096, note: 4000 } as const;

const keyPattern = /^[a-z][a-z0-9_]{1,62}$/;

export const isValidActionKey = (key: string) => keyPattern.test(key);

/** Fields people wrote, which a command may not overwrite (the server enforces the full list). */
const forbidden = new Set(["title", "description"]);

/**
 * Parses the patch text an admin typed: a JSON object without title or description, non-empty unless the action
 * has a note (a note-only action such as "Chased the vendor").
 */
export function parsePatch(text: string, { hasNote = false }: { hasNote?: boolean } = {}): { patch: Record<string, unknown> } | { error: string } {
  if (hasNote && text.trim() === "") return { patch: {} };
  let value: unknown;
  try {
    value = JSON.parse(text);
  } catch {
    return { error: "Enter valid JSON, such as {\"priority\": 1}." };
  }
  if (typeof value !== "object" || value === null || Array.isArray(value)) return { error: "Enter a JSON object of fields to set." };
  const keys = Object.keys(value);
  if (keys.length === 0 && !hasNote) return { error: "Set at least one field, or give the action a note." };
  const blocked = keys.filter((k) => forbidden.has(k));
  if (blocked.length > 0) return { error: `A command can't set ${blocked.join(" or ")}.` };
  // Measured as compact JSON, as the server does, so indentation doesn't count.
  if (JSON.stringify(value).length > workItemCommandLimits.patch) return { error: `At most ${workItemCommandLimits.patch} characters of JSON.` };
  return { patch: value as Record<string, unknown> };
}

/** A short reading of the patch for lists: "priority 1, status pending". */
export function describePatch(patch: Record<string, unknown>): string {
  return Object.entries(patch)
    .map(([k, v]) => `${k} ${typeof v === "object" && v !== null ? JSON.stringify(v) : String(v)}`)
    .join(", ");
}

/** Why applying failed, in words: the action's values are checked against this item like any edit. */
export function workItemCommandError(error: unknown): string {
  if (error instanceof ApiError && error.status === 412) return "Someone else changed this item. Reload it, then try again.";
  const fields = Object.entries(fieldErrors(error)).map(([path, message]) => (path ? `${path}: ${message}` : message));
  if (fields.length > 0) return fields.join(" ");
  return error instanceof Error ? error.message : "The action couldn't be applied.";
}
