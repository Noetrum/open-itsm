import { Link } from "@tanstack/react-router";
import { useMe, useTimeline, useType, useWorkItem, useWorkItemSla } from "@/api/queries";
import type { WorkItem } from "@/api/client";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { canReadCmdb } from "@/cmdb/cmdbModel";
import { WorkItemCis } from "@/cmdb/WorkItemCis";
import { SlaTimers } from "@/sla/SlaTimers";
import { AddNoteForm } from "@/workItems/AddNoteForm";
import { Timeline } from "@/workItems/Timeline";

const dateFormat = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "short" });

function Detail({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <div>
      <dt className="text-xs text-muted-foreground">{label}</dt>
      <dd className="text-sm">{children}</dd>
    </div>
  );
}

/** What a requester needs to follow their request; routing details stay in the console. */
function PortalSummary({ item, typeName }: { item: WorkItem; typeName: string }) {
  return (
    <dl className="grid grid-cols-2 gap-3 sm:grid-cols-4">
      <Detail label="Status">{item.statusLabel}</Detail>
      <Detail label="Type">{typeName}</Detail>
      <Detail label="Raised">{dateFormat.format(new Date(item.createdAt))}</Detail>
      <Detail label="Updated">{dateFormat.format(new Date(item.updatedAt))}</Detail>
    </dl>
  );
}

function Summary({ item }: { item: WorkItem }) {
  return (
    <dl className="grid grid-cols-2 gap-3 sm:grid-cols-4">
      <Detail label="Status">{item.statusLabel}</Detail>
      <Detail label="Priority">{item.priority}</Detail>
      <Detail label="Requester">{item.requester.displayName}</Detail>
      <Detail label="Created">{dateFormat.format(new Date(item.createdAt))}</Detail>
      <Detail label="Assignment group">{item.assignmentGroup?.name ?? "—"}</Detail>
      <Detail label="Assignee">{item.assignee?.displayName ?? "—"}</Detail>
      <Detail label="Type">{item.typeKey}</Detail>
      <Detail label="Updated">{dateFormat.format(new Date(item.updatedAt))}</Detail>
    </dl>
  );
}

/** A work item with its timeline. The portal variant is the requester's view: plainer, and without SLA details. */
export function WorkItemPage({ id, portal = false }: { id: string; portal?: boolean }) {
  const item = useWorkItem(id);
  const timeline = useTimeline(id);
  const sla = useWorkItemSla(id, { enabled: !portal });
  const type = useType(item.data?.typeKey ?? "");
  const me = useMe();

  if (item.isPending) return <p className="text-muted-foreground">Loading…</p>;
  if (item.isError) {
    return (
      <p role="alert" className="text-destructive">
        {item.error.message}
      </p>
    );
  }

  // Only shapes the form; the server decides per item whether the caller may write internal notes.
  const permissions = me.data?.permissions.map((p) => p.permission) ?? [];
  const canComment = permissions.includes("workitems.comment");
  const canWriteInternal = canComment && permissions.includes("workitems.read_internal");
  const canUpdate = permissions.includes("workitems.update");
  const extLabels = Object.fromEntries((type.data?.fields ?? []).map((f) => [f.key, f.label]));

  return (
    <section className="grid gap-6">
      <div>
        {portal ? (
          <Link to="/portal" className="text-sm text-muted-foreground underline-offset-4 hover:underline">
            ← My requests
          </Link>
        ) : (
          <Link to="/work-items" className="text-sm text-muted-foreground underline-offset-4 hover:underline">
            ← Work items
          </Link>
        )}
        <h1 className="mt-1 text-xl font-semibold">
          <span className="mr-2 font-mono text-muted-foreground">{item.data.number}</span>
          {item.data.title}
        </h1>
      </div>

      <Card className="grid gap-4">
        {portal ? <PortalSummary item={item.data} typeName={type.data?.name ?? item.data.typeKey} /> : <Summary item={item.data} />}
        {item.data.description && <p className="whitespace-pre-wrap text-sm">{item.data.description}</p>}
      </Card>

      {!portal && sla.data && sla.data.timers.length > 0 && (
        <Card className="grid gap-3">
          <h2 className="font-semibold">SLA</h2>
          <SlaTimers sla={sla.data} />
        </Card>
      )}

      {!portal && canReadCmdb(me.data) && <WorkItemCis workItemId={id} canEdit={canUpdate} />}

      <div className="grid gap-3">
        <h2 className="font-semibold">Timeline</h2>
        {canComment && (
          <Card>
            <AddNoteForm workItemId={id} canWriteInternal={canWriteInternal && !portal} />
          </Card>
        )}
        {timeline.isError ? (
          <p role="alert" className="text-destructive">
            {timeline.error.message}
          </p>
        ) : timeline.isPending ? (
          <p className="text-muted-foreground">Loading…</p>
        ) : (
          <>
            <Timeline entries={timeline.data.pages.flatMap((p) => p.items)} extLabels={extLabels} />
            {timeline.hasNextPage && (
              <Button variant="outline" onClick={() => void timeline.fetchNextPage()} disabled={timeline.isFetchingNextPage}>
                {timeline.isFetchingNextPage ? "Loading…" : "Load older"}
              </Button>
            )}
          </>
        )}
      </div>
    </section>
  );
}
