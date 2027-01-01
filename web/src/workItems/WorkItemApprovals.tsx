import { ApiError } from "@/api/client";
import { useChangeApproval, useWorkItemApprovals } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { ApprovalCard } from "./ApprovalCard";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { t } from "@/i18n/i18n";

interface WorkItemApprovalsProps {
  workItemId: string;
  /** Only shapes the UI; the server checks the caller may edit this change. */
  canRequest: boolean;
  /** Shows nothing without approvals: catalog requests that need one have it from the start. */
  hideWhenNone?: boolean;
}

/** Approval of a change or catalog request: the current request and earlier ones, and asking for approval. */
export function WorkItemApprovals({ workItemId, canRequest, hideWhenNone = false }: WorkItemApprovalsProps) {
  const approvals = useWorkItemApprovals(workItemId);
  const change = useChangeApproval(workItemId);
  const list = approvals.data ?? [];
  const pending = list.some((a) => a.status === "Pending");
  const approved = list.some((a) => a.status === "Approved");
  const requestError = change.error instanceof ApiError || change.error instanceof Error ? change.error.message : null;

  if (hideWhenNone && !approvals.isError && list.length === 0) return null;

  return (
    <Card className="grid gap-3">
      <div className="flex items-center justify-between gap-2">
        <h2 className="font-semibold">{t("Approval")}</h2>
        {canRequest && !pending && !approved && (
          <Button size="sm" variant="outline" disabled={change.isPending} onClick={() => change.mutate({ action: "request" })}>
            {t("Request approval")}
          </Button>
        )}
      </div>
      {requestError && (
        <p role="alert" className="text-sm text-destructive">
          {requestError}
        </p>
      )}
      {approvals.isError ? (
        <ErrorMessage onRetry={() => void approvals.refetch()}>{approvals.error.message}</ErrorMessage>
      ) : approvals.isPending ? (
        <Loading />
      ) : list.length === 0 ? (
        <p className="text-sm text-muted-foreground">{t("Not requested. Normal and emergency changes need approval before work starts, and editing the plan, window, risk, type or team afterwards needs it again.")}</p>
      ) : (
        <div className="grid gap-3">
          {list.map((approval) => (
            <ApprovalCard key={approval.id} approval={approval} canWithdraw={canRequest} />
          ))}
        </div>
      )}
    </Card>
  );
}
