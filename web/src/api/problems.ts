import { ApiError } from "./client";
import { t } from "@/i18n/i18n";

/** Flattens problem-details `errors` (path → messages) to the first message per path. */
export function fieldErrors(error: unknown): Record<string, string> {
  if (!(error instanceof ApiError) || error.problem.errors === undefined) return {};
  return Object.fromEntries(Object.entries(error.problem.errors).map(([path, messages]) => [path, messages[0] ?? t("Invalid.")]));
}
