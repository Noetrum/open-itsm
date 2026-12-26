import type { BadgeTone } from "@/components/ui/badge";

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
  const labels: Record<string, string> = { Pending: "Awaiting approval", Approved: "Approved", Rejected: "Rejected", Cancelled: "Withdrawn", Superseded: "Superseded by an edit", Expired: "Expired without a decision", Waiting: "Not reached" };
  return labels[status] ?? status;
}

/** Problems with a decision before it's sent: a rejection needs a reason. */
export function decisionError(verdict: "Approved" | "Rejected", comment: string): string | null {
  if (comment.length > 2000) return "At most 2000 characters.";
  return verdict === "Rejected" && comment.trim() === "" ? "Say why you're rejecting it, so the requester knows what to change." : null;
}
