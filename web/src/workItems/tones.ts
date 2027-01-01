import type { BadgeTone } from "@/components/ui/badge";

/** Status color by state category, so admin-defined statuses get sensible colors too. */
export function statusTone(stateCategory: string): BadgeTone {
  switch (stateCategory) {
    case "New":
      return "info";
    case "Active":
      return "accent";
    case "Pending":
      return "warning";
    case "Resolved":
      return "success";
    default:
      return "neutral";
  }
}

/** An item in use is fine; one that's off needs a look, unless it's gone for good. */
export function ciStatusTone(status: string): BadgeTone {
  switch (status) {
    case "Active":
      return "success";
    case "Inactive":
      return "warning";
    default:
      return "neutral";
  }
}

/** Priority 1 is the most urgent; unknown values stay neutral. */
export function priorityTone(priority: number): BadgeTone {
  return (["danger", "caution", "warning", "info", "neutral"] as const)[priority - 1] ?? "neutral";
}

/** Severity 1 (critical) to 4 (low). */
export function severityTone(severity: number): BadgeTone {
  return (["danger", "caution", "warning", "info"] as const)[severity - 1] ?? "neutral";
}
