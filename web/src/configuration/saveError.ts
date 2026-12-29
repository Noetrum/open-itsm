import { ApiError } from "@/api/client";
import { fieldErrors } from "@/api/problems";

/** A failed save's message for the top of the form, unless the server named the fields at fault. */
export function saveError(error: unknown, what: string): string | undefined {
  if (!(error instanceof ApiError)) return error instanceof Error ? error.message : undefined;
  if (error.status === 412) return `Someone else changed this ${what}. Reload it to see their changes, then save again.`;
  return Object.keys(fieldErrors(error)).length === 0 ? error.message : undefined;
}
