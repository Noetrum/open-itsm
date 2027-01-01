import { Link } from "@tanstack/react-router";
import { CatalogAnswers } from "@/catalog/CatalogAnswers";
import { useMe, useMyApprovals, type PendingApproval } from "@/api/queries";
import { Card } from "@/components/ui/card";
import { isStaff } from "@/portal/portalModel";
import { ApprovalCard } from "@/workItems/ApprovalCard";
import { PageTitle } from "@/components/ui/PageTitle";
import { EmptyState, ErrorMessage, Loading } from "@/components/ui/states";
import { CircleCheck } from "lucide-react";
import { locale, shipped, t } from "@/i18n/i18n";

const dateFormat = new Intl.DateTimeFormat(locale(), { dateStyle: "medium", timeStyle: "short" });

function Field({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <div className="grid gap-0.5">
      <dt className="text-xs font-medium text-muted-foreground">{label}</dt>
      <dd className="text-sm">{children}</dd>
    </div>
  );
}

function Plan({ label, text }: { label: string; text: string | null }) {
  if (!text) return null;
  return (
    <div className="grid gap-0.5">
      <h3 className="text-xs font-medium text-muted-foreground">{label}</h3>
      <p className="whitespace-pre-wrap break-words text-sm">{text}</p>
    </div>
  );
}

/** Who a request is for, why, and what they answered. */
function RequestDetails({ item }: { item: PendingApproval["item"] }) {
  return (
    <>
      <dl className="grid grid-cols-2 gap-3 sm:grid-cols-4">
        <Field label={t("Requested by")}>{item.requester.displayName}</Field>
        <Field label={t("For")}>{item.requestedFor?.displayName ?? item.requester.displayName}</Field>
      </dl>
      {item.catalogRequest && <CatalogAnswers request={item.catalogRequest} />}
      {item.description && <p className="whitespace-pre-wrap break-words text-sm">{item.description}</p>}
      <Plan label={t("Why they need it")} text={item.businessJustification} />
    </>
  );
}

function ChangeDetails({ item }: { item: PendingApproval["item"] }) {
  const plannedWindow = item.plannedStartAt && item.plannedEndAt ? `${dateFormat.format(new Date(item.plannedStartAt))} – ${dateFormat.format(new Date(item.plannedEndAt))}` : t("Not planned");
  return (
    <>
      <dl className="grid grid-cols-2 gap-3 sm:grid-cols-4">
        <Field label={t("Change type")}>{item.changeType ? shipped(item.changeType) : t("Not set")}</Field>
        <Field label={t("Risk")}>{item.risk ?? t("Not set")}</Field>
        <Field label={t("Impact")}>{item.impact ?? t("Not set")}</Field>
        <Field label={t("Window")}>{plannedWindow}</Field>
      </dl>
      {item.description && <p className="whitespace-pre-wrap break-words text-sm">{item.description}</p>}
      <Plan label={t("Implementation plan")} text={item.implementationPlan} />
      <Plan label={t("Backout plan")} text={item.backoutPlan} />
      <Plan label={t("Test plan")} text={item.testPlan} />
    </>
  );
}

/** What an approver needs to decide, shown even when they can't open the item itself. */
function PendingItem({ pending, canOpen }: { pending: PendingApproval; canOpen: boolean }) {
  const { item, approval } = pending;
  return (
    <Card className="grid gap-4">
      <div className="flex flex-wrap items-baseline gap-2">
        {canOpen ? (
          <Link to="/work-items/$id" params={{ id: item.id }} className="font-mono text-primary underline-offset-4 hover:underline">
            {item.number}
          </Link>
        ) : (
          <span className="font-mono text-muted-foreground">{item.number}</span>
        )}
        <h2 className="text-lg font-semibold">{item.title}</h2>
      </div>
      {item.coreTypeKey === "change" ? <ChangeDetails item={item} /> : <RequestDetails item={item} />}
      <ApprovalCard approval={approval} canWithdraw={false} />
    </Card>
  );
}

/** Approvals waiting for the signed-in person's decision. Open to everyone: managers approve requests without any role. */
export function ApprovalsPage() {
  const me = useMe();
  const pending = useMyApprovals();

  return (
    <section className="grid gap-4">
      <PageTitle>{t("Approvals")}</PageTitle>
      {pending.isError ? (
        <ErrorMessage onRetry={() => void pending.refetch()}>{pending.error.message}</ErrorMessage>
      ) : pending.isPending ? (
        <Loading />
      ) : pending.data.length === 0 ? (
        <EmptyState icon={CircleCheck}>{t("Nothing is waiting for your decision.")}</EmptyState>
      ) : (
        pending.data.map((p) => <PendingItem key={p.approval.id} pending={p} canOpen={isStaff(me.data)} />)
      )}
    </section>
  );
}
