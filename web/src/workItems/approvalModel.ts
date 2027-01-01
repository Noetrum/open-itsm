import type { BadgeTone } from "@/components/ui/badge";
import { t } from "@/i18n/i18n";

type Me = { permissions: readonly { permission: string }[] } | undefined;

/** Holds workitems.approve: may decide approvals they're named on. Only shapes the UI; the API decides. */
export function canApprove(me: Me): boolean {
  return me?.permissions.some((p) => p.permission === "workitems.approve") ?? false;
}

/** Colors for approval and stage states; states added later stay neutral. */
export function approvalTone(status: string): BadgeTone {
  switch (status) {
    case "Approved":
      return "success";
    case "Rejected":
      return "danger";
    case "Pending":
      return "warning";
    default:
      return "neutral";
  }
}

export function approvalStatusLabel(status: string): string {
  const labels: Record<string, string> = { Pending: t("Awaiting approval"), Approved: t("Approved"), Rejected: t("Rejected"), Cancelled: t("Withdrawn"), Superseded: t("Superseded by an edit"), Expired: t("Expired without a decision"), Waiting: t("Not reached") };
  return labels[status] ?? status;
}

/** Problems with a decision before it's sent: a rejection needs a reason. */
export function decisionError(verdict: "Approved" | "Rejected", comment: string): string | null {
  if (comment.length > 2000) return t("At most 2000 characters.");
  return verdict === "Rejected" && comment.trim() === "" ? t("Say why you're rejecting it, so the requester knows what to change.") : null;
}
