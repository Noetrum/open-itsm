import { Link } from "@tanstack/react-router";
import { useMe, useMyApprovals, type PendingApproval } from "@/api/queries";
import { Card } from "@/components/ui/card";
import { ApprovalCard } from "@/workItems/ApprovalCard";
import { canApprove } from "@/workItems/approvalModel";

const dateFormat = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "short" });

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

/** What an approver needs to decide, shown even when they can't open the change itself. */
function PendingItem({ pending }: { pending: PendingApproval }) {
  const { item, approval } = pending;
  const plannedWindow = item.plannedStartAt && item.plannedEndAt ? `${dateFormat.format(new Date(item.plannedStartAt))} – ${dateFormat.format(new Date(item.plannedEndAt))}` : "Not planned";
  return (
    <Card className="grid gap-4">
      <div className="flex flex-wrap items-baseline gap-2">
        <Link to="/work-items/$id" params={{ id: item.id }} className="font-mono text-primary underline-offset-4 hover:underline">
          {item.number}
        </Link>
        <h2 className="text-lg font-semibold">{item.title}</h2>
      </div>
      <dl className="grid grid-cols-2 gap-3 sm:grid-cols-4">
        <Field label="Change type">{item.changeType ?? "Not set"}</Field>
        <Field label="Risk">{item.risk ?? "Not set"}</Field>
        <Field label="Impact">{item.impact ?? "Not set"}</Field>
        <Field label="Window">{plannedWindow}</Field>
      </dl>
      {item.description && <p className="whitespace-pre-wrap break-words text-sm">{item.description}</p>}
      <Plan label="Implementation plan" text={item.implementationPlan} />
      <Plan label="Backout plan" text={item.backoutPlan} />
      <Plan label="Test plan" text={item.testPlan} />
      <ApprovalCard approval={approval} canWithdraw={false} />
    </Card>
  );
}

/** Approvals waiting for the signed-in person's decision. */
export function ApprovalsPage() {
  const me = useMe();
  const allowed = canApprove(me.data);
  const pending = useMyApprovals({ enabled: allowed });

  if (me.isPending) return <p className="text-muted-foreground">Loading…</p>;
  if (!allowed) return <p className="text-muted-foreground">You don't approve changes.</p>;

  return (
    <section className="grid gap-4">
      <h1 className="text-2xl font-semibold">Approvals</h1>
      {pending.isError ? (
        <p role="alert" className="text-destructive">
          {pending.error.message}
        </p>
      ) : pending.isPending ? (
        <p className="text-muted-foreground">Loading…</p>
      ) : pending.data.length === 0 ? (
        <p className="text-muted-foreground">Nothing is waiting for your decision.</p>
      ) : (
        pending.data.map((p) => <PendingItem key={p.approval.id} pending={p} />)
      )}
    </section>
  );
}
