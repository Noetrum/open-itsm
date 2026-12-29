import { Link } from "@tanstack/react-router";
import { useState } from "react";
import { useMe, useTimeline, useType, useWorkItem, useWorkItemCapabilities, useWorkItemSla } from "@/api/queries";
import type { ResolvedType, WorkItem } from "@/api/client";
import { Button } from "@/components/ui/button";
import { Badge } from "@/components/ui/badge";
import { CatalogAnswers } from "@/catalog/CatalogAnswers";
import { Card } from "@/components/ui/card";
import { canReadCmdb } from "@/cmdb/cmdbModel";
import { WorkItemCis } from "@/cmdb/WorkItemCis";
import { SlaTimers } from "@/sla/SlaTimers";
import { AddNoteForm } from "@/workItems/AddNoteForm";
import { displayItil, itilValuesOf, portalPaths, type CoreField, type ItilValue } from "@/workItems/itilModel";
import { lastListSearch } from "@/workItems/listSearch";
import { PriorityBadge, SeverityBadge, StatusBadge } from "@/workItems/WorkItemBadges";
import { WorkItemEditor } from "@/workItems/WorkItemEditor";
import { WorkItemCommands } from "@/workItems/WorkItemCommands";
import { WorkItemApprovals } from "@/workItems/WorkItemApprovals";
import { WorkItemEscalations } from "@/workItems/WorkItemEscalations";
import { WorkItemFulfilment } from "@/workItems/WorkItemFulfilment";
import { WorkItemRelations } from "@/workItems/WorkItemRelations";
import { Timeline } from "@/workItems/Timeline";
import { extensionDisplay } from "@/forms/extensionDisplay";
import { ExtensionValue } from "@/forms/ExtensionValue";
import { canReadArticles } from "@/knowledge/knowledgeModel";
import { WorkItemArticles } from "@/knowledge/WorkItemArticles";

const dateFormat = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "short" });

function Detail({ label, className, children }: { label: string; className?: string; children: React.ReactNode }) {
  return (
    <div className={className}>
      <dt className="text-xs font-medium text-muted-foreground">{label}</dt>
      <dd className="text-sm">{children}</dd>
    </div>
  );
}

const formatDate = (iso: string) => dateFormat.format(new Date(iso));

function ItilValueText({ item, field, value }: { item: WorkItem; field: CoreField; value: ItilValue }) {
  if (field.path === "severity" && typeof value === "number") return <SeverityBadge severity={value} label={displayItil(field, value) ?? ""} />;
  if (field.kind === "Person") return <>{item.itil.requestedFor?.displayName ?? "—"}</>;
  const text = displayItil(field, value, formatDate) ?? "—";
  return field.kind === "LongText" ? <span className="whitespace-pre-wrap">{text}</span> : <>{text}</>;
}

/** The built-in ITIL values, labelled from the type's lists; unset ones show as a dash. */
function ItilDetails({ item, fields, className }: { item: WorkItem; fields: readonly CoreField[]; className?: string }) {
  const values = itilValuesOf(item);
  return (
    <>
      {fields.map((field) => (
        <Detail key={field.path} label={field.label} className={className}>
          <ItilValueText item={item} field={field} value={values[field.path] ?? null} />
        </Detail>
      ))}
    </>
  );
}

/** What a requester needs to follow their request; routing details stay in the console. */
function PortalSummary({ item, type }: { item: WorkItem; type: ResolvedType | undefined }) {
  return (
    <dl className="grid grid-cols-2 gap-3 sm:grid-cols-4">
      <Detail label="Status">
        <StatusBadge label={item.statusLabel} stateCategory={item.stateCategory} />
      </Detail>
      <Detail label="Type">{type?.name ?? item.typeKey}</Detail>
      <Detail label="Raised">{formatDate(item.createdAt)}</Detail>
      <Detail label="Updated">{formatDate(item.updatedAt)}</Detail>
      <ItilDetails item={item} fields={(type?.coreFields ?? []).filter((f) => portalPaths.includes(f.path))} />
    </dl>
  );
}

function Summary({ item, type }: { item: WorkItem; type: ResolvedType | undefined }) {
  return (
    <dl className="grid grid-cols-2 gap-3 sm:grid-cols-4">
      <Detail label="Status">
        <StatusBadge label={item.statusLabel} stateCategory={item.stateCategory} />
      </Detail>
      <Detail label="Priority">
        <PriorityBadge priority={item.priority} />
      </Detail>
      <Detail label="Requester">{item.requester.displayName}</Detail>
      <Detail label="Created">{dateFormat.format(new Date(item.createdAt))}</Detail>
      <Detail label="Assignment group">{item.assignmentGroup?.name ?? "—"}</Detail>
      <Detail label="Assignee">{item.assignee?.displayName ?? "—"}</Detail>
      <Detail label="Type">{type?.name ?? item.typeKey}</Detail>
      <Detail label="Updated">{dateFormat.format(new Date(item.updatedAt))}</Detail>
      <ItilDetails item={item} fields={(type?.coreFields ?? []).filter((f) => f.kind !== "LongText")} />
      {extensionDisplay(type?.fields ?? [], item.ext).map((v) => (
        <Detail key={`ext-${v.key}`} label={v.label}>
          <span className="break-words whitespace-pre-wrap">
            <ExtensionValue value={v} />
          </span>
        </Detail>
      ))}
      <ItilDetails item={item} fields={(type?.coreFields ?? []).filter((f) => f.kind === "LongText")} className="col-span-2 sm:col-span-4" />
    </dl>
  );
}

/** A work item with its timeline. The portal variant is the requester's view: plainer, and without SLA details. */
export function WorkItemPage({ id, portal = false }: { id: string; portal?: boolean }) {
  const item = useWorkItem(id);
  const [editing, setEditing] = useState(false);
  const timeline = useTimeline(id);
  const sla = useWorkItemSla(id, { enabled: !portal });
  const type = useType(item.data?.item.typeKey ?? "");
  const me = useMe();
  const capabilities = useWorkItemCapabilities(id);

  if (item.isPending) return <p role="status" className="text-muted-foreground">Loading…</p>;
  if (item.isError) {
    return (
      <p role="alert" className="text-destructive">
        {item.error.message}
      </p>
    );
  }

  // What this caller may do with this item, within each permission's scope; hidden until known. Only shapes the page:
  // the server checks every action again.
  const permissions = me.data?.permissions.map((p) => p.permission) ?? [];
  const canComment = capabilities.data?.canComment ?? false;
  const canWriteInternal = capabilities.data?.canWriteInternal ?? false;
  const canUpdate = capabilities.data?.canUpdate ?? false;
  const canReadPeople = permissions.includes("people.read");
  const { item: workItem, etag } = item.data;
  const extLabels = Object.fromEntries((type.data?.fields ?? []).map((f) => [f.key, f.label]));

  return (
    <section className="grid gap-6">
      <div>
        {portal ? (
          <Link to="/portal" className="text-sm text-muted-foreground underline-offset-4 hover:underline">
            ← My requests
          </Link>
        ) : (
          <Link to="/work-items" search={lastListSearch()} className="text-sm text-muted-foreground underline-offset-4 hover:underline">
            ← Work items
          </Link>
        )}
        <h1 className="mt-1 flex flex-wrap items-center gap-x-2 gap-y-1 text-xl font-semibold">
          <span className="font-mono text-primary">{workItem.number}</span>
          <span>{workItem.title}</span>
          <StatusBadge label={workItem.statusLabel} stateCategory={workItem.stateCategory} />
          {workItem.itil.majorIncident && <Badge tone="danger">Major incident</Badge>}
        </h1>
      </div>

      <Card className="grid gap-4">
        {!portal && editing && type.data ? (
          <WorkItemEditor item={workItem} etag={etag} type={type.data} canReadPeople={canReadPeople} canAssign={capabilities.data?.canAssign ?? false} onDone={() => setEditing(false)} />
        ) : (
          <>
            {portal ? <PortalSummary item={workItem} type={type.data} /> : <Summary item={workItem} type={type.data} />}
            {workItem.description && <p className="whitespace-pre-wrap text-sm">{workItem.description}</p>}
            {!portal && canUpdate && type.data && (
              <div className="grid gap-3">
                <div>
                  <Button variant="outline" size="sm" onClick={() => setEditing(true)}>
                    Edit
                  </Button>
                </div>
                <WorkItemCommands workItemId={id} typeKey={workItem.typeKey} etag={etag} />
              </div>
            )}
          </>
        )}
      </Card>

      {workItem.catalogRequest && workItem.catalogRequest.answers.length > 0 && (
        <Card className="grid gap-3">
          <h2 className="font-semibold">Request details</h2>
          <CatalogAnswers request={workItem.catalogRequest} />
        </Card>
      )}

      {!portal && sla.data && sla.data.timers.length > 0 && (
        <Card className="grid gap-3">
          <h2 className="font-semibold">SLA</h2>
          <SlaTimers sla={sla.data} />
        </Card>
      )}

      {!portal && workItem.coreTypeKey === "change" && <WorkItemApprovals workItemId={id} canRequest={canUpdate} />}
      {workItem.catalogRequest && <WorkItemApprovals workItemId={id} canRequest={!portal && canUpdate} hideWhenNone />}

      {(workItem.catalogRequest || workItem.coreTypeKey === "task") && <WorkItemFulfilment workItemId={id} portal={portal} />}

      {!portal && <WorkItemRelations workItemId={id} coreTypeKey={workItem.coreTypeKey} canEdit={canUpdate} />}

      {!portal && permissions.includes("workitems.read_internal") && <WorkItemEscalations item={workItem} canEscalate={capabilities.data?.canEscalate ?? false} />}

      {!portal && canReadCmdb(me.data) && <WorkItemCis workItemId={id} canEdit={canUpdate} />}

      {canReadArticles(me.data) && <WorkItemArticles workItemId={id} canEdit={canUpdate} portal={portal} />}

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
          <p role="status" className="text-muted-foreground">Loading…</p>
        ) : (
          <>
            <Timeline entries={timeline.data.pages.flatMap((p) => p.items)} extLabels={extLabels} coreFields={type.data?.coreFields} />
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
