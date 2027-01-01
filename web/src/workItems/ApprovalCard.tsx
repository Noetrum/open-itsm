import { useState } from "react";
import { ApiError } from "@/api/client";
import { useChangeApproval, type Approval, type ApprovalVerdict } from "@/api/queries";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Textarea } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { approvalStatusLabel, approvalTone, decisionError } from "./approvalModel";
import { confirmAction } from "@/components/ui/confirm";
import { locale, t } from "@/i18n/i18n";

const dateFormat = new Intl.DateTimeFormat(locale(), { dateStyle: "medium", timeStyle: "short" });

function problem(error: unknown): string | undefined {
  if (error instanceof ApiError) return error.message;
  return error instanceof Error ? error.message : undefined;
}

/** Approve or reject the stage awaiting the caller's decision. */
function DecisionForm({ approval }: { approval: Approval }) {
  const change = useChangeApproval(approval.workItemId);
  const [comment, setComment] = useState("");
  const [invalid, setInvalid] = useState<string | null>(null);
  const decide = (verdict: ApprovalVerdict) => {
    const error = decisionError(verdict, comment);
    setInvalid(error);
    if (error === null) change.mutate({ action: "decide", approvalId: approval.id, verdict, comment: comment.trim() || null });
  };
  const id = `decision-${approval.id}`;
  const stage = approval.stages[approval.currentStage];

  return (
    <div className="grid gap-2 rounded-md border border-amber-300 bg-amber-50/60 p-3 dark:border-amber-700/60 dark:bg-amber-950/30">
      <Label htmlFor={id}>{stage ? t("Your decision ({stage})", { stage: stage.name }) : t("Your decision")}</Label>
      <Textarea id={id} rows={2} value={comment} placeholder={t("Comment (required to reject)")} onChange={(e) => setComment(e.target.value)} />
      {(invalid ?? problem(change.error)) && (
        <p role="alert" className="text-sm text-destructive">
          {invalid ?? problem(change.error)}
        </p>
      )}
      <div className="flex gap-2">
        <Button size="sm" disabled={change.isPending} onClick={() => decide("Approved")}>
          {t("Approve")}
        </Button>
        <Button size="sm" variant="outline" disabled={change.isPending} onClick={() => decide("Rejected")}>
          {t("Reject")}
        </Button>
      </div>
    </div>
  );
}

/** One approval request: its stages in order, who can decide each, and the decisions so far. */
export function ApprovalCard({ approval, canWithdraw }: { approval: Approval; canWithdraw: boolean }) {
  const change = useChangeApproval(approval.workItemId);

  return (
    <div className="grid gap-3 rounded-md border border-border p-3">
      <div className="flex flex-wrap items-center gap-2">
        <span className="font-medium">{approval.policyName}</span>
        <Badge tone={approvalTone(approval.status)}>{approvalStatusLabel(approval.status)}</Badge>
        <span className="text-xs text-muted-foreground">
          {t("Requested by {name}, {when}", { name: approval.requestedBy.displayName, when: dateFormat.format(new Date(approval.requestedAt)) })}
        </span>
        {canWithdraw && approval.status === "Pending" && (
          <Button
            size="sm"
            variant="ghost"
            className="ml-auto"
            disabled={change.isPending}
            onClick={async () => {
              if (await confirmAction({ title: t("Withdraw this approval request?"), action: t("Withdraw request") })) change.mutate({ action: "cancel", approvalId: approval.id });
            }}
          >
            {t("Withdraw")}
          </Button>
        )}
      </div>
      {approval.requestComment && <p className="whitespace-pre-wrap break-words text-sm text-muted-foreground">{approval.requestComment}</p>}
      <ol className="grid gap-2">
        {approval.stages.map((stage, index) => (
          <li key={stage.key} className="grid gap-1 text-sm">
            <div className="flex flex-wrap items-center gap-2">
              <span className="text-xs text-muted-foreground">{index + 1}.</span>
              <span className="font-medium">{stage.name}</span>
              <Badge tone={approvalTone(stage.status)}>{approvalStatusLabel(stage.status)}</Badge>
            </div>
            <p className="pl-5 text-xs text-muted-foreground">{t("Approvers: {names}", { names: stage.approvers.map((a) => a.displayName).join(", ") || t("none") })}</p>
            {stage.decisions.map((d) => (
              <p key={`${d.person.id}-${d.decidedAt}`} className="pl-5 text-xs">
                <span className={d.verdict === "Rejected" ? "font-medium text-destructive" : "font-medium text-emerald-700 dark:text-emerald-400"}>
                  {d.verdict === "Rejected" ? t("Rejected") : t("Approved")}
                </span>{" "}
                {t("by {name}, {when}", { name: d.person.displayName, when: dateFormat.format(new Date(d.decidedAt)) })}
                {d.comment && <span className="text-muted-foreground">: {d.comment}</span>}
              </p>
            ))}
          </li>
        ))}
      </ol>
      {approval.canDecide && <DecisionForm approval={approval} />}
      {problem(change.error) && (
        <p role="alert" className="text-sm text-destructive">
          {problem(change.error)}
        </p>
      )}
    </div>
  );
}
