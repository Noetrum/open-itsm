import { FormActions } from "@/forms/FormActions";
import { FormSection } from "@/forms/FormSection";
import { FormAlert } from "@/forms/FormAlert";
import { Link, useNavigate } from "@tanstack/react-router";
import { CalendarClock, ClipboardList, FileText, Rocket } from "lucide-react";
import { useState } from "react";
import { ApiError } from "@/api/client";
import { fieldErrors } from "@/api/problems";
import { useDeleteRelease, useMe, useRelease, useReleaseChange, useReleases, useSaveRelease, useWorkItems, type Release } from "@/api/queries";
import { Badge } from "@/components/ui/badge";
import { Button, buttonVariants } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { confirmAction } from "@/components/ui/confirm";
import { Input, Select, Textarea } from "@/components/ui/input";
import { PageHeader } from "@/components/ui/PageHeader";
import { EmptyState, ErrorMessage, Loading } from "@/components/ui/states";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { FormRow } from "@/forms/FormRow";
import { invalidProps } from "@/forms/invalidProps";
import { fromLocalInput, toLocalInput } from "@/forms/localDateTime";
import { useUnsavedWarning } from "@/forms/useUnsavedWarning";
import { HelpLink } from "@/help/HelpLink";
import { canManageReleases, changeWarning, formatWindow, releaseStatuses, releaseTone, statusName } from "@/releases/releaseModel";
import { listError } from "@/search/searchText";
import { SearchBox } from "@/workItems/SearchBox";
import { StatusBadge } from "@/workItems/WorkItemBadges";

const backClass = "text-sm text-muted-foreground underline-offset-4 hover:underline";
const back = (
  <Link to="/releases" className={backClass}>
    ← Releases
  </Link>
);

export function ReleasesPage() {
  const releases = useReleases();
  const canManage = canManageReleases(useMe().data);
  return (
    <section className="grid gap-4">
      <PageHeader
        back={
          <Link to="/change-calendar" className={backClass}>
            ← Change calendar
          </Link>
        }
        title={
          <>
            Releases <HelpLink topic="releases" />
          </>
        }
        description="Changes that go out together."
        actions={
          canManage && (
            <Link to="/releases/new" className={buttonVariants()}>
              New release
            </Link>
          )
        }
      />
      {releases.isPending ? (
        <Loading />
      ) : releases.isError ? (
        <ErrorMessage onRetry={() => void releases.refetch()}>{releases.error.message}</ErrorMessage>
      ) : releases.data.items.length === 0 ? (
        <EmptyState icon={Rocket}>No releases yet.</EmptyState>
      ) : (
        <>
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>Name</TableHead>
                <TableHead>Status</TableHead>
                <TableHead>Planned</TableHead>
                <TableHead>Changes</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {releases.data.items.map((r) => (
                <TableRow key={r.id}>
                  <TableCell>
                    <Link to="/releases/$id" params={{ id: r.id }} className="font-medium text-primary underline-offset-4 hover:underline">
                      {r.name}
                    </Link>
                  </TableCell>
                  <TableCell>
                    <Badge tone={releaseTone(r.status)}>{statusName(r.status)}</Badge>
                  </TableCell>
                  <TableCell>{formatWindow(r)}</TableCell>
                  <TableCell>{r.changes}</TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
          {releases.data.isTruncated && <p className="text-sm text-muted-foreground">Only the first 200 are shown.</p>}
        </>
      )}
    </section>
  );
}

function Editor({ start, onDone }: { start?: Release; onDone: () => void }) {
  const navigate = useNavigate();
  const save = useSaveRelease();
  // The version shown when the form opened: a refetch mustn't pair these values with a newer one.
  const [existing] = useState(start && { id: start.id, version: start.version });
  const [name, setName] = useState(start?.name ?? "");
  const [status, setStatus] = useState<Release["status"]>(start?.status ?? "Planning");
  const [from, setFrom] = useState(toLocalInput(start?.plannedStartAt));
  const [until, setUntil] = useState(toLocalInput(start?.plannedEndAt));
  const [description, setDescription] = useState(start?.description ?? "");
  const [plan, setPlan] = useState(start?.plan ?? "");
  const [dirty, setDirty] = useState(false);
  useUnsavedWarning(dirty);
  const errors = fieldErrors(save.error);
  const problem =
    save.error instanceof ApiError && save.error.status === 412
      ? "Someone else changed this release. Reload the page to see their change, then save again."
      : save.error && Object.keys(errors).length === 0
        ? save.error.message
        : undefined;

  const submit = async (e: React.FormEvent) => {
    e.preventDefault();
    const open = start?.changes.filter((c) => c.stateCategory !== "Resolved" && c.stateCategory !== "Closed").length ?? 0;
    if (status === "Completed" && start?.status !== "Completed" && open > 0) {
      const description = `${open === 1 ? "1 change in it is" : `${open} changes in it are`} still open. Completing the release doesn't close them.`;
      if (!(await confirmAction({ title: "Complete this release?", description, action: "Complete" }))) return;
    }
    save.mutate(
      {
        request: { name, status, description: description.trim() || null, plan: plan.trim() || null, plannedStartAt: fromLocalInput(from, start?.plannedStartAt), plannedEndAt: fromLocalInput(until, start?.plannedEndAt) },
        ...(existing && { existing }),
      },
      {
        onSuccess: (saved) => {
          setDirty(false);
          if (existing) onDone();
          else void navigate({ to: "/releases/$id", params: { id: saved.id }, ignoreBlocker: true });
        },
      },
    );
  };

  return (
    <section className="mx-auto grid w-full max-w-3xl gap-4">
      <PageHeader back={back} title={start ? `Edit ${start.name}` : "New release"} />
      <Card>
        <form noValidate aria-label="Release" className="grid gap-4" onSubmit={(e) => void submit(e)} onChange={() => setDirty(true)}>
          <FormSection title="Basics" icon={FileText} className="sm:grid-cols-2">
            <FormRow id="release-name" label="Name" required message={errors.name}>
              <Input id="release-name" value={name} maxLength={200} onChange={(e) => setName(e.target.value)} {...invalidProps("release-name", errors.name)} />
            </FormRow>
            <FormRow id="release-status" label="Status" message={errors.status}>
              <Select id="release-status" value={status} onChange={(e) => setStatus(e.target.value as Release["status"])}>
                {releaseStatuses.map((s) => (
                  <option key={s} value={s}>
                    {statusName(s)}
                  </option>
                ))}
              </Select>
            </FormRow>
            <div className="sm:col-span-2">
              <FormRow id="release-description" label="Description" message={errors.description}>
                <Textarea id="release-description" rows={2} value={description} maxLength={4000} onChange={(e) => setDescription(e.target.value)} {...invalidProps("release-description", errors.description)} />
              </FormRow>
            </div>
          </FormSection>
          <FormSection title="Planned window" icon={CalendarClock} className="sm:grid-cols-2">
            <FormRow id="release-start" label="Planned start" message={errors.plannedStartAt}>
              <Input id="release-start" type="datetime-local" value={from} onChange={(e) => setFrom(e.target.value)} />
            </FormRow>
            <FormRow id="release-end" label="Planned end" message={errors.plannedEndAt}>
              <Input id="release-end" type="datetime-local" value={until} onChange={(e) => setUntil(e.target.value)} {...invalidProps("release-end", errors.plannedEndAt)} />
            </FormRow>
          </FormSection>
          <FormSection title="Rollout" icon={ClipboardList}>
            <FormRow id="release-plan" label="Plan" hint="The steps, how it's tested, and how to go back." message={errors.plan}>
              <Textarea id="release-plan" rows={10} value={plan} maxLength={32000} onChange={(e) => setPlan(e.target.value)} {...invalidProps("release-plan", errors.plan)} />
            </FormRow>
          </FormSection>
          {problem && (
            <FormAlert>
              {problem}
            </FormAlert>
          )}
          <FormActions>
            <Button type="submit" disabled={save.isPending}>
              {save.isPending ? "Saving…" : "Save release"}
            </Button>
            <Button variant="outline" disabled={save.isPending} onClick={onDone}>
              Cancel
            </Button>
          </FormActions>
        </form>
      </Card>
    </section>
  );
}

export function NewReleasePage() {
  const navigate = useNavigate();
  return <Editor onDone={() => void navigate({ to: "/releases" })} />;
}

const onlyChanges = JSON.stringify({ "==": [{ var: "coreTypeKey" }, "change"] });

function Changes({ release, canManage }: { release: Release; canManage: boolean }) {
  const change = useReleaseChange(release.id);
  const [adding, setAdding] = useState(false);
  const [q, setQ] = useState("");
  const found = useWorkItems(onlyChanges, q, { enabled: q !== "" });
  const candidates = (found.data?.pages.flatMap((p) => p.items) ?? []).filter((i) => !release.changes.some((c) => c.id === i.id)).slice(0, 10);
  return (
    <Card className="grid gap-3">
      <div className="flex items-center justify-between gap-2">
        <h2 className="font-semibold">Changes</h2>
        {canManage && (
          <Button size="sm" variant="outline" aria-expanded={adding} onClick={() => setAdding(!adding)}>
            {adding ? "Done" : "Add"}
          </Button>
        )}
      </div>
      {release.changes.length === 0 ? (
        <p className="text-sm text-muted-foreground">{release.hiddenChanges > 0 ? "None that you can see." : "None yet."}</p>
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Change</TableHead>
              <TableHead>Status</TableHead>
              <TableHead>Planned</TableHead>
              {canManage && (
                <TableHead>
                  <span className="sr-only">Actions</span>
                </TableHead>
              )}
            </TableRow>
          </TableHeader>
          <TableBody>
            {release.changes.map((c) => {
              const warning = changeWarning(c, release);
              return (
                <TableRow key={c.id}>
                  <TableCell>
                    <Link to="/work-items/$id" params={{ id: c.id }} className="text-primary underline-offset-4 hover:underline">
                      <span className="font-mono">{c.number}</span> {c.title}
                    </Link>
                  </TableCell>
                  <TableCell>
                    <StatusBadge label={c.statusLabel} stateCategory={c.stateCategory} />
                  </TableCell>
                  <TableCell>
                    {formatWindow(c)} {warning && <Badge tone="warning">{warning}</Badge>}
                  </TableCell>
                  {canManage && (
                    <TableCell className="text-right">
                      <Button size="sm" variant="ghost" aria-label={`Remove ${c.number}`} disabled={change.isPending} onClick={() => change.mutate({ changeId: c.id, add: false })}>
                        Remove
                      </Button>
                    </TableCell>
                  )}
                </TableRow>
              );
            })}
          </TableBody>
        </Table>
      )}
      {release.hiddenChanges > 0 && (
        <p className="text-sm text-muted-foreground">
          {release.hiddenChanges === 1 ? "1 other change isn't" : `${release.hiddenChanges} other changes aren't`} shown, because you can&apos;t open {release.hiddenChanges === 1 ? "it" : "them"}.
        </p>
      )}
      {adding && (
        <div className="grid gap-3 rounded-md border p-3">
          <SearchBox id="release-change-search" label="Find a change" placeholder="Number or words" onSearch={setQ} />
          {q !== "" &&
            (found.isError ? (
              <ErrorMessage onRetry={() => void found.refetch()}>{listError(found.error)}</ErrorMessage>
            ) : found.isPending ? (
              <p className="text-sm text-muted-foreground">Searching…</p>
            ) : candidates.length === 0 ? (
              <p className="text-sm text-muted-foreground">No other changes match.</p>
            ) : (
              <ul className="grid gap-1">
                {candidates.map((i) => (
                  <li key={i.id} className="flex items-center justify-between gap-2 text-sm">
                    <span>
                      <span className="mr-2 font-mono text-muted-foreground">{i.number}</span>
                      {i.title}
                    </span>
                    <Button size="sm" variant="outline" aria-label={`Add ${i.number}`} disabled={change.isPending} onClick={() => change.mutate({ changeId: i.id, add: true })}>
                      Add
                    </Button>
                  </li>
                ))}
              </ul>
            ))}
        </div>
      )}
      {change.isError && <ErrorMessage>{change.error.message}</ErrorMessage>}
    </Card>
  );
}

export function ReleasePage({ id }: { id: string }) {
  const navigate = useNavigate();
  const release = useRelease(id);
  const remove = useDeleteRelease();
  const canManage = canManageReleases(useMe().data);
  const [editing, setEditing] = useState(false);
  if (release.isPending) return <Loading />;
  if (release.isError) return <ErrorMessage onRetry={() => void release.refetch()}>{release.error.message}</ErrorMessage>;
  const r = release.data;
  if (editing) return <Editor start={r} onDone={() => setEditing(false)} />;
  const askToDelete = async () => {
    if (!(await confirmAction({ title: `Delete “${r.name}”?`, description: "Its changes stay as they are.", action: "Delete release" }))) return;
    remove.mutate({ id: r.id, version: r.version }, { onSuccess: () => void navigate({ to: "/releases" }) });
  };
  return (
    <section className="grid gap-4">
      <PageHeader
        back={back}
        title={r.name}
        description={r.description}
        actions={
          canManage && (
            <>
              <Button variant="outline" onClick={() => setEditing(true)}>
                Edit
              </Button>
              <Button variant="destructive-outline" disabled={remove.isPending} onClick={() => void askToDelete()}>
                Delete
              </Button>
            </>
          )
        }
      />
      {remove.error && <ErrorMessage>{remove.error.message}</ErrorMessage>}
      <p className="flex flex-wrap items-center gap-3 text-sm">
        <Badge tone={releaseTone(r.status)}>{statusName(r.status)}</Badge> {formatWindow(r)}
      </p>
      <Changes release={r} canManage={canManage} />
      <Card className="grid gap-2">
        <h2 className="font-semibold">Plan</h2>
        {r.plan ? <p className="text-sm whitespace-pre-wrap">{r.plan}</p> : <p className="text-sm text-muted-foreground">Not written yet.</p>}
      </Card>
    </section>
  );
}
