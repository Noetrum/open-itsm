import { Megaphone } from "lucide-react";
import { useState, type FormEvent } from "react";
import { announcementState, kindOf, kinds } from "@/announcements/announcementModel";
import { ApiError } from "@/api/client";
import { fieldErrors } from "@/api/problems";
import { useAnnouncements, useDeleteAnnouncement, useSaveAnnouncement, type ManagedAnnouncement, type SaveAnnouncementRequest } from "@/api/queries";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { confirmAction } from "@/components/ui/confirm";
import { Input, Select, Textarea } from "@/components/ui/input";
import { PageTitle } from "@/components/ui/PageTitle";
import { EmptyState, ErrorMessage, Loading } from "@/components/ui/states";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { FormRow } from "@/forms/FormRow";
import { invalidProps } from "@/forms/invalidProps";
import { toLocalInput } from "@/forms/localDateTime";
import { HelpLink } from "@/help/HelpLink";
import { formatDateTime } from "@/lib/dates";

function problemOf(error: Error | null): string | undefined {
  if (error === null || Object.keys(fieldErrors(error)).length > 0) return undefined;
  if (error instanceof ApiError && error.status === 412) return "Someone else changed this announcement. Close this form and open it again to see their change.";
  return error.message;
}

const toInstant = (local: string) => (local === "" ? null : new Date(local).toISOString());

/** Keeps the seconds of a time the form shows only to the minute, unless it was changed. */
const unlessChanged = (local: string, original: string | null | undefined) => (original && local === toLocalInput(original) ? original : toInstant(local));

function AnnouncementForm({ initial, onDone }: { initial?: ManagedAnnouncement; onDone: () => void }) {
  // The version shown when the form opened: a refetch mustn't pair these values with a newer one.
  const [existing] = useState(initial && { id: initial.id, etag: initial.etag });
  const save = useSaveAnnouncement();
  const [kind, setKind] = useState<SaveAnnouncementRequest["kind"]>(initial?.kind ?? "Information");
  const [audience, setAudience] = useState<SaveAnnouncementRequest["audience"]>(initial?.audience ?? "Everyone");
  const [title, setTitle] = useState(initial?.title ?? "");
  const [body, setBody] = useState(initial?.body ?? "");
  const [from, setFrom] = useState(toLocalInput(initial?.showFrom));
  const [until, setUntil] = useState(toLocalInput(initial?.showUntil));
  const errors = fieldErrors(save.error);
  const problem = problemOf(save.error);

  const submit = (event: FormEvent) => {
    event.preventDefault();
    save.mutate(
      {
        request: {
          kind,
          audience,
          title,
          body: body.trim() === "" ? null : body,
          showFrom: unlessChanged(from, initial?.showFrom),
          showUntil: unlessChanged(until, initial?.showUntil),
        },
        existing,
      },
      { onSuccess: onDone },
    );
  };

  return (
    <form noValidate onSubmit={submit} className="grid gap-4" aria-label={initial ? `Edit ${initial.title}` : "New announcement"}>
      <div className="grid gap-4 sm:grid-cols-2">
        <FormRow id="announcement-kind" label="Kind" message={errors.kind}>
          <Select id="announcement-kind" value={kind} onChange={(e) => setKind(e.target.value as typeof kind)} {...invalidProps("announcement-kind", errors.kind)}>
            {kinds.map((k) => (
              <option key={k.value} value={k.value}>
                {k.label}
              </option>
            ))}
          </Select>
        </FormRow>
        <FormRow id="announcement-audience" label="Who sees it" message={errors.audience}>
          <Select id="announcement-audience" value={audience} onChange={(e) => setAudience(e.target.value as typeof audience)} {...invalidProps("announcement-audience", errors.audience)}>
            <option value="Everyone">Everyone, also in the portal</option>
            <option value="Staff">Staff only</option>
          </Select>
        </FormRow>
      </div>
      <FormRow id="announcement-title" label="Title" required message={errors.title}>
        <Input id="announcement-title" value={title} maxLength={200} onChange={(e) => setTitle(e.target.value)} {...invalidProps("announcement-title", errors.title)} />
      </FormRow>
      <FormRow id="announcement-body" label="Text" hint="What's affected, and when people can expect news. Plain text." message={errors.body}>
        <Textarea id="announcement-body" value={body} maxLength={4000} onChange={(e) => setBody(e.target.value)} {...invalidProps("announcement-body", errors.body)} />
      </FormRow>
      <div className="grid gap-4 sm:grid-cols-2">
        <FormRow id="announcement-from" label="Show from" hint="Empty is now." message={errors.showFrom}>
          <Input id="announcement-from" type="datetime-local" value={from} onChange={(e) => setFrom(e.target.value)} {...invalidProps("announcement-from", errors.showFrom)} />
        </FormRow>
        <FormRow id="announcement-until" label="Show until" hint="Empty is until you end it." message={errors.showUntil}>
          <Input id="announcement-until" type="datetime-local" value={until} onChange={(e) => setUntil(e.target.value)} {...invalidProps("announcement-until", errors.showUntil)} />
        </FormRow>
      </div>
      {problem && (
        <p role="alert" className="text-sm text-destructive">
          {problem}
        </p>
      )}
      <div className="flex gap-2">
        <Button type="submit" disabled={save.isPending}>
          {save.isPending ? "Saving…" : "Save"}
        </Button>
        <Button type="button" variant="outline" onClick={onDone}>
          Cancel
        </Button>
      </div>
    </form>
  );
}

function AnnouncementRow({ announcement: a, now, disabled, onEdit }: { announcement: ManagedAnnouncement; now: number; disabled: boolean; onEdit: () => void }) {
  const save = useSaveAnnouncement();
  const remove = useDeleteAnnouncement();
  const state = announcementState(a, now);
  const kind = kindOf(a.kind);
  const busy = disabled || save.isPending || remove.isPending;
  const error = save.error ?? remove.error;

  const end = () =>
    save.mutate({
      request: { kind: a.kind, audience: a.audience, title: a.title, body: a.body, showFrom: a.showFrom, showUntil: new Date().toISOString() },
      existing: { id: a.id, etag: a.etag },
    });
  const askToDelete = async () => {
    if (await confirmAction({ title: `Delete “${a.title}”?`, description: "It disappears from everyone's pages and from this list.", action: "Delete announcement" })) {
      remove.mutate({ id: a.id, etag: a.etag });
    }
  };

  return (
    <TableRow>
      <TableCell>
        <span className="font-medium break-words">{a.title}</span>
        {error && (
          <p role="alert" className="text-sm text-destructive">
            {problemOf(error) ?? error.message}
          </p>
        )}
      </TableCell>
      <TableCell>
        <Badge tone={kind.tone}>{kind.label}</Badge>
      </TableCell>
      <TableCell>{a.audience === "Staff" ? "Staff" : "Everyone"}</TableCell>
      <TableCell>
        {state}
        <span className="block text-xs text-muted-foreground">
          {formatDateTime(a.showFrom)} – {a.showUntil ? formatDateTime(a.showUntil) : "until ended"}
        </span>
      </TableCell>
      <TableCell>
        <div className="flex flex-wrap justify-end gap-2">
          {state === "Shown now" && (
            <Button size="sm" variant="outline" disabled={busy} onClick={end} aria-label={`End ${a.title}`}>
              End now
            </Button>
          )}
          <Button size="sm" variant="outline" disabled={busy} onClick={onEdit} aria-label={`Edit ${a.title}`}>
            Edit
          </Button>
          <Button size="sm" variant="outline" disabled={busy} onClick={() => void askToDelete()} aria-label={`Delete ${a.title}`}>
            Delete
          </Button>
        </div>
      </TableCell>
    </TableRow>
  );
}

/** Where outages, maintenance and other news for everyone are written. */
export function AnnouncementsPage() {
  const announcements = useAnnouncements();
  const [editing, setEditing] = useState<ManagedAnnouncement | "new" | null>(null);
  const done = () => setEditing(null);

  return (
    <section className="grid gap-4">
      <div className="flex items-end justify-between gap-4">
        <div>
          <PageTitle>
            Announcements <HelpLink topic="announcements" />
          </PageTitle>
          <p className="text-sm text-muted-foreground">Outages, planned maintenance and other news, shown at the top of every page while they last.</p>
        </div>
        {editing === null && (
          <Button className="shrink-0" onClick={() => setEditing("new")}>
            New announcement
          </Button>
        )}
      </div>
      {editing !== null && (
        <Card>
          <AnnouncementForm key={editing === "new" ? "new" : editing.id} initial={editing === "new" ? undefined : editing} onDone={done} />
        </Card>
      )}
      {announcements.isPending ? (
        <Loading />
      ) : announcements.isError ? (
        <ErrorMessage onRetry={() => void announcements.refetch()}>{announcements.error.message}</ErrorMessage>
      ) : announcements.data.length === 0 ? (
        <EmptyState icon={Megaphone}>No announcements yet.</EmptyState>
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Title</TableHead>
              <TableHead>Kind</TableHead>
              <TableHead>For</TableHead>
              <TableHead>Shown</TableHead>
              <TableHead>
                <span className="sr-only">Actions</span>
              </TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {announcements.data.map((a) => (
              <AnnouncementRow key={a.id} announcement={a} now={announcements.dataUpdatedAt} disabled={editing !== null} onEdit={() => setEditing(a)} />
            ))}
          </TableBody>
        </Table>
      )}
    </section>
  );
}
