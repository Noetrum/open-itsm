import { ApiError } from "@/api/client";
import { fieldErrors } from "@/api/problems";
import { locale, t } from "@/i18n/i18n";

/** Server limits (WorkItemCommand.*, and WorkItemCommandService.BulkUpdatePatchMaxLength for `bulkPatch`). */
export const workItemCommandLimits = { name: 100, patch: 4096, bulkPatch: 64_000, note: 4000 } as const;

const keyPattern = /^[a-z][a-z0-9_]{1,62}$/;

export const isValidActionKey = (key: string) => keyPattern.test(key);

const eitherOf = new Intl.ListFormat(locale(), { type: "disjunction" });

/** Fields people wrote, which a command may not overwrite (the server enforces the full list). */
const forbidden = new Set(["title", "description"]);

/**
 * Parses the patch text an admin typed: a JSON object without title or description, non-empty unless the command
 * has a note (a note-only command such as "Chased the vendor"). `withText` allows the title and description too,
 * which need a higher `maxLength`.
 */
export function parsePatch(text: string, { hasNote = false, withText = false, maxLength = workItemCommandLimits.patch }: { hasNote?: boolean; withText?: boolean; maxLength?: number } = {}): { patch: Record<string, unknown> } | { error: string } {
  if (hasNote && text.trim() === "") return { patch: {} };
  let value: unknown;
  try {
    value = JSON.parse(text);
  } catch {
    return { error: t("Enter valid JSON, such as {example}.", { example: '{"priority": 1}' }) };
  }
  if (typeof value !== "object" || value === null || Array.isArray(value)) return { error: t("Enter a JSON object of fields to set.") };
  const keys = Object.keys(value);
  if (keys.length === 0 && !hasNote) return { error: t("Set at least one field, or give the command a note.") };
  const blocked = withText ? [] : keys.filter((k) => forbidden.has(k));
  if (blocked.length > 0) return { error: t("A command can't set {fields}.", { fields: eitherOf.format(blocked) }) };
  // Measured as compact JSON, as the server does, so indentation doesn't count.
  if (JSON.stringify(value).length > maxLength) return { error: t("That's too much text: at most {max} characters of JSON.", { max: maxLength.toLocaleString(locale()) }) };
  return { patch: value as Record<string, unknown> };
}

/** What a command may set on a configuration item, whose name and description people wrote. */
const ciFields = ["status", "ownerGroupId", "ext"];

/** Parses the patch of a configuration item command, which always sets something: these commands have no note. */
export function parseCiPatch(text: string): { patch: Record<string, unknown> } | { error: string } {
  const parsed = parsePatch(text, { hasNote: true });
  if ("error" in parsed) return parsed;
  const keys = Object.keys(parsed.patch);
  if (keys.length === 0) return { error: t("Set at least one field.") };
  const unknown = keys.filter((k) => !ciFields.includes(k));
  return unknown.length > 0 ? { error: t("A command can't set {fields} on configuration items.", { fields: eitherOf.format(unknown) }) } : parsed;
}

/** Why applying failed, in words: the command's values are checked against this item like any edit. */
export function workItemCommandError(error: unknown): string {
  if (error instanceof ApiError && error.status === 412) return t("Someone else changed this item. Reload it, then try again.");
  const fields = Object.entries(fieldErrors(error)).map(([path, message]) => (path ? `${path}: ${message}` : message));
  if (fields.length > 0) return fields.join(" ");
  return error instanceof Error ? error.message : t("The command couldn't be applied.");
}
