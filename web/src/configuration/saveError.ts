import { ApiError } from "@/api/client";
import { fieldErrors } from "@/api/problems";
import { t } from "@/i18n/i18n";

const changedElsewhere = {
  type: t("Someone else changed this type. Reload it to see their changes, then save again."),
  field: t("Someone else changed this field. Reload it to see their changes, then save again."),
  rule: t("Someone else changed this rule. Reload it to see their changes, then save again."),
  lifecycle: t("Someone else changed this lifecycle. Reload it to see their changes, then save again."),
  list: t("Someone else changed this list. Reload it to see their changes, then save again."),
} as const;

/** A failed save's message for the top of the form, unless the server named the fields at fault. */
export function saveError(error: unknown, what: keyof typeof changedElsewhere): string | undefined {
  if (!(error instanceof ApiError)) return error instanceof Error ? error.message : undefined;
  if (error.status === 412) return changedElsewhere[what];
  return Object.keys(fieldErrors(error)).length === 0 ? error.message : undefined;
}
