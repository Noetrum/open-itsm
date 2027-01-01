import { Link } from "@tanstack/react-router";
import { Pencil } from "lucide-react";
import { useState } from "react";
import { useMe, useTimeline, useType, useWorkItem, useWorkItemCapabilities, useWorkItemSla, type TimelineFilter } from "@/api/queries";
import { ApiError, type ResolvedType, type WorkItem } from "@/api/client";
import { Button } from "@/components/ui/button";
import { Badge } from "@/components/ui/badge";
import { CatalogAnswers } from "@/catalog/CatalogAnswers";
import { Card } from "@/components/ui/card";
import { canReadCmdb } from "@/cmdb/cmdbModel";
import { WorkItemCis } from "@/cmdb/WorkItemCis";
import { ChatPanel } from "@/chat/ChatPanel";
import { SlaTimers } from "@/sla/SlaTimers";
import { AddNoteForm } from "@/workItems/AddNoteForm";
import { displayItil, itilValuesOf, portalPaths, type CoreField, type ItilValue } from "@/workItems/itilModel";
import { lastListSearch } from "@/workItems/listSearch";
import { PriorityBadge, SeverityBadge, StatusBadge } from "@/workItems/WorkItemBadges";
import { WorkItemEditor } from "@/workItems/WorkItemEditor";
import { WorkItemCommands } from "@/workItems/WorkItemCommands";
import { WorkItemApprovals } from "@/workItems/WorkItemApprovals";
import { WorkItemAttachments } from "@/workItems/WorkItemAttachments";
import { WatchingWithoutAccess, WorkItemWatchers } from "@/workItems/WorkItemWatchers";
import { canReadReleases } from "@/releases/releaseModel";
import { WorkItemRelease } from "@/releases/WorkItemRelease";
import { WorkItemTime } from "@/time/WorkItemTime";
import { WorkItemSurvey } from "@/surveys/WorkItemSurvey";
import { WorkItemEscalations } from "@/workItems/WorkItemEscalations";
import { WorkItemFulfilment } from "@/workItems/WorkItemFulfilment";
import { WorkItemRelations } from "@/workItems/WorkItemRelations";
import { Timeline } from "@/workItems/Timeline";
import { extensionDisplay } from "@/forms/extensionDisplay";
import { ExtensionValue } from "@/forms/ExtensionValue";
import { canReadArticles } from "@/knowledge/knowledgeModel";
import { WorkItemArticles } from "@/knowledge/WorkItemArticles";
import { PageHeader } from "@/components/ui/PageHeader";
import { useUnsavedWarning } from "@/forms/useUnsavedWarning";
import { formatDateTime } from "@/lib/dates";
import { cn } from "@/lib/utils";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { shipped, t } from "@/i18n/i18n";


function Detail({ label, className, children }: { label: string; className?: string; children: React.ReactNode }) {
  return (
    <div className={cn("grid min-w-0 content-start gap-0.5", className)}>
      <dt className="text-xs font-medium text-muted-foreground">{label}</dt>
      <dd className="min-w-0 text-sm break-words">{children}</dd>
    </div>
  );
}

function ItilValueText({ item, field, value }: { item: WorkItem; field: CoreField; value: ItilValue }) {
  if (field.path === "severity" && typeof value === "number") return <SeverityBadge severity={value} label={displayItil(field, value) ?? ""} />;
  if (field.kind === "Person") return <>{item.itil.requestedFor?.displayName ?? "—"}</>;
  const text = displayItil(field, value, formatDateTime) ?? "—";
  return field.kind === "LongText" ? <span className="whitespace-pre-wrap">{text}</span> : <>{text}</>;
}

/** The built-in ITIL values, labelled from the type's lists; unset ones show as a dash. */
function ItilDetails({ item, fields, className }: { item: WorkItem; fields: readonly CoreField[]; className?: string }) {
  const values = itilValuesOf(item);
  return (
    <>
      {fields.map((field) => (
        <Detail key={field.path} label={shipped(field.label)} className={className}>
          <ItilValueText item={item} field={field} value={values[field.path] ?? null} />
        </Detail>
      ))}
    </>
  );
}

/** What a requester needs to follow their request; routing details stay in the console. */
function PortalSummary({ item, type }: { item: WorkItem; type: ResolvedType | undefined }) {
  return (
    <dl className="grid grid-cols-2 gap-x-4 gap-y-4">
      <Detail label={t("Status")}>
        <StatusBadge label={item.statusLabel} stateCategory={item.stateCategory} />
      </Detail>
      <Detail label={t("Type")}>{shipped(type?.name ?? item.typeKey)}</Detail>
      <Detail label={t("Raised")}>{formatDateTime(item.createdAt)}</Detail>
      <Detail label={t("Updated")}>{formatDateTime(item.updatedAt)}</Detail>
      <ItilDetails item={item} fields={(type?.coreFields ?? []).filter((f) => portalPaths.includes(f.path))} />
    </dl>
  );
}

function Summary({ item, type }: { item: WorkItem; type: ResolvedType | undefined }) {
  return (
    <dl className="grid grid-cols-2 gap-x-4 gap-y-4">
      <Detail label={t("Status")}>
        <StatusBadge label={item.statusLabel} stateCategory={item.stateCategory} />
      </Detail>
      <Detail label={t("Priority")}>
        <PriorityBadge priority={item.priority} />
      </Detail>
      <Detail label={t("Requester")}>{item.requester.displayName}</Detail>
      <Detail label={t("Created")}>{formatDateTime(item.createdAt)}</Detail>
      <Detail label={t("Assignment group")}>{item.assignmentGroup?.name ?? "—"}</Detail>
      <Detail label={t("Assignee")}>{item.assignee?.displayName ?? "—"}</Detail>
      <Detail label={t("Type")}>{shipped(type?.name ?? item.typeKey)}</Detail>
      <Detail label={t("Updated")}>{formatDateTime(item.updatedAt)}</Detail>
      <ItilDetails item={item} fields={(type?.coreFields ?? []).filter((f) => f.kind !== "LongText")} />
      {extensionDisplay(type?.fields ?? [], item.ext).map((v) => (
        <Detail key={`ext-${v.key}`} label={v.label}>
          <span className="break-words whitespace-pre-wrap">
            <ExtensionValue value={v} />
          </span>
        </Detail>
      ))}
    </dl>
  );
}

const timelineViews: { show: TimelineFilter; label: string }[] = [
  { show: "All", label: t("All|timeline") },
  { show: "Notes", label: t("Notes") },
  { show: "Changes", label: t("History") },
];

/** A work item with its timeline. The portal variant is the requester's view: plainer, and without SLA details. */
export function WorkItemPage({ id, portal = false }: { id: string; portal?: boolean }) {
  const item = useWorkItem(id);
  const [editing, setEditing] = useState(false);
  const [edited, setEdited] = useState(false);
  const [noteDraft, setNoteDraft] = useState(false);
  const [chatDraft, setChatDraft] = useState(false);
  useUnsavedWarning(edited || noteDraft || chatDraft);
  const [show, setShow] = useState<TimelineFilter>("All");
  const timeline = useTimeline(id, show);
  const sla = useWorkItemSla(id, { enabled: !portal });
  const type = useType(item.data?.item.typeKey ?? "");
  const me = useMe();
  const capabilities = useWorkItemCapabilities(id);

  if (item.isPending) return <Loading />;
  if (item.isError) {
    return (
      <div className="grid gap-4">
        <ErrorMessage onRetry={() => void item.refetch()}>{item.error.message}</ErrorMessage>
        {item.error instanceof ApiError && item.error.status === 404 && <WatchingWithoutAccess workItemId={id} />}
      </div>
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

  const longFields = portal ? [] : (type.data?.coreFields ?? []).filter((f) => f.kind === "LongText");
  const mayEdit = !portal && canUpdate && type.data !== undefined;
  const stopEditing = () => {
    setEditing(false);
    setEdited(false);
  };

  return (
    <section className="grid gap-6">
      <div className="grid gap-3">
        <PageHeader
          back={
            portal ? (
              <Link to="/portal" className="text-sm text-muted-foreground underline-offset-4 hover:underline">
                {t("← My requests")}
              </Link>
            ) : (
              <Link to="/work-items" search={lastListSearch()} className="text-sm text-muted-foreground underline-offset-4 hover:underline">
                {t("← Work items")}
              </Link>
            )
          }
          title={
            <>
              <span className="font-mono text-xl text-primary">{workItem.number}</span>
              <span className="min-w-0 break-words">{workItem.title}</span>
              <StatusBadge label={workItem.statusLabel} stateCategory={workItem.stateCategory} />
              {!portal && <PriorityBadge priority={workItem.priority} />}
              {workItem.itil.majorIncident && <Badge tone="danger">{t("Major incident")}</Badge>}
            </>
          }
          actions={
            mayEdit &&
            !editing && (
              <Button variant="outline" onClick={() => setEditing(true)}>
                <Pencil aria-hidden="true" />
                {t("Edit")}
              </Button>
            )
          }
        />
        {mayEdit && !editing && <WorkItemCommands workItemId={id} typeKey={workItem.typeKey} etag={etag} />}
      </div>

      <div className="grid items-start gap-6 xl:grid-cols-[minmax(0,1fr)_22rem]">
        <div className="grid min-w-0 gap-6">
          {editing && mayEdit && type.data && (
            <Card onChange={() => setEdited(true)}>
              <WorkItemEditor item={workItem} etag={etag} type={type.data} canReadPeople={canReadPeople} canAssign={capabilities.data?.canAssign ?? false} onDone={stopEditing} />
            </Card>
          )}

          <ChatPanel workItemId={id} onDraftChange={setChatDraft} />

          <Card className="grid gap-4">
            <h2 className="font-semibold">{t("Description")}</h2>
            {workItem.description ? <p className="text-sm break-words whitespace-pre-wrap">{workItem.description}</p> : <p className="text-sm text-muted-foreground">{t("No description.")}</p>}
            {longFields.length > 0 && (
              <dl className="grid gap-4 border-t pt-4">
                <ItilDetails item={workItem} fields={longFields} />
              </dl>
            )}
          </Card>

          {workItem.catalogRequest && workItem.catalogRequest.answers.length > 0 && (
            <Card className="grid gap-3">
              <h2 className="font-semibold">{t("Request details")}</h2>
              <CatalogAnswers request={workItem.catalogRequest} />
            </Card>
          )}

          {!portal && workItem.coreTypeKey === "change" && <WorkItemApprovals workItemId={id} canRequest={canUpdate} />}
          {workItem.catalogRequest && <WorkItemApprovals workItemId={id} canRequest={!portal && canUpdate} hideWhenNone />}
          {(workItem.catalogRequest || workItem.coreTypeKey === "task") && <WorkItemFulfilment workItemId={id} portal={portal} />}

          <WorkItemAttachments workItemId={id} canAttach={capabilities.data?.canAttach ?? false} canAttachInternal={canWriteInternal && !portal} />

          <div className="grid gap-4">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <h2 className="font-semibold">{t("Timeline")}</h2>
              {!portal && (
                <div role="group" aria-label={t("Show on the timeline")} className="flex gap-0.5">
                  {timelineViews.map((view) => (
                    <Button key={view.show} size="sm" variant={show === view.show ? "outline" : "ghost"} aria-pressed={show === view.show} onClick={() => setShow(view.show)}>
                      {view.label}
                    </Button>
                  ))}
                </div>
              )}
            </div>
            {canComment && (
              <Card className="p-4">
                <AddNoteForm workItemId={id} canWriteInternal={canWriteInternal && !portal} onDraftChange={setNoteDraft} />
              </Card>
            )}
            {timeline.isError ? (
              <ErrorMessage onRetry={() => void timeline.refetch()}>{timeline.error.message}</ErrorMessage>
            ) : timeline.isPending ? (
              <Loading />
            ) : (
              <>
                <Timeline entries={timeline.data.pages.flatMap((p) => p.items)} fields={type.data?.fields ?? []} coreFields={type.data?.coreFields} empty={show === "Notes" ? t("No notes yet.") : undefined} />
                {timeline.hasNextPage && (
                  <Button variant="outline" onClick={() => void timeline.fetchNextPage()} disabled={timeline.isFetchingNextPage}>
                    {timeline.isFetchingNextPage ? t("Loading…") : t("Load older")}
                  </Button>
                )}
              </>
            )}
          </div>
        </div>

        <div className="grid min-w-0 gap-6">
          <WorkItemSurvey workItemId={id} />
          <Card className="grid gap-4">
            <h2 className="font-semibold">{t("Details")}</h2>
            {portal ? <PortalSummary item={workItem} type={type.data} /> : <Summary item={workItem} type={type.data} />}
          </Card>
          {!portal && sla.data && sla.data.timers.length > 0 && (
            <Card className="grid gap-3">
              <h2 className="font-semibold">{t("SLA")}</h2>
              <SlaTimers sla={sla.data} />
            </Card>
          )}
          {!portal && <WorkItemTime workItemId={id} />}
          <WorkItemWatchers workItemId={id} portal={portal} />
          {!portal && <WorkItemRelations workItemId={id} coreTypeKey={workItem.coreTypeKey} canEdit={canUpdate} />}
          {!portal && workItem.coreTypeKey === "change" && canReadReleases(me.data) && <WorkItemRelease workItemId={id} />}
          {!portal && canReadCmdb(me.data) && <WorkItemCis workItemId={id} canEdit={canUpdate} />}
          {canReadArticles(me.data) && <WorkItemArticles workItemId={id} canEdit={canUpdate} portal={portal} />}
          {!portal && permissions.includes("workitems.read_internal") && <WorkItemEscalations item={workItem} canEscalate={capabilities.data?.canEscalate ?? false} />}
        </div>
      </div>
    </section>
  );
}
