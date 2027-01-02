import { FormActions } from "@/forms/FormActions";
import { FormSection } from "@/forms/FormSection";
import { FormAlert } from "@/forms/FormAlert";
import { CalendarClock, Megaphone } from "lucide-react";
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
import { fromLocalInput, toLocalInput } from "@/forms/localDateTime";
import { HelpLink } from "@/help/HelpLink";
import { formatDateTime } from "@/lib/dates";
import { t } from "@/i18n/i18n";

function problemOf(error: Error | null): string | undefined {
  if (error === null || Object.keys(fieldErrors(error)).length > 0) return undefined;
  if (error instanceof ApiError && error.status === 412) return t("Someone else changed this announcement. Close this form and open it again to see their change.");
  return error.message;
}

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
          showFrom: fromLocalInput(from, initial?.showFrom),
          showUntil: fromLocalInput(until, initial?.showUntil),
        },
        existing,
      },
      { onSuccess: onDone },
    );
  };

  return (
    <form noValidate onSubmit={submit} className="grid gap-4" aria-label={initial ? t("Edit {title}", { title: initial.title }) : t("New announcement")}>
      <FormSection title={t("Announcement")} icon={Megaphone}>
        <div className="grid gap-4 sm:grid-cols-2">
          <FormRow id="announcement-kind" label={t("Kind")} message={errors.kind}>
            <Select id="announcement-kind" value={kind} onChange={(e) => setKind(e.target.value as typeof kind)} {...invalidProps("announcement-kind", errors.kind)}>
              {kinds.map((k) => (
                <option key={k.value} value={k.value}>
                  {k.label}
                </option>
              ))}
            </Select>
          </FormRow>
          <FormRow id="announcement-audience" label={t("Who sees it")} message={errors.audience}>
            <Select id="announcement-audience" value={audience} onChange={(e) => setAudience(e.target.value as typeof audience)} {...invalidProps("announcement-audience", errors.audience)}>
              <option value="Everyone">{t("Everyone, also in the portal")}</option>
              <option value="Staff">{t("Staff only")}</option>
            </Select>
          </FormRow>
        </div>
        <FormRow id="announcement-title" label={t("Title")} required message={errors.title}>
          <Input id="announcement-title" value={title} maxLength={200} onChange={(e) => setTitle(e.target.value)} {...invalidProps("announcement-title", errors.title)} />
        </FormRow>
        <FormRow id="announcement-body" label={t("Text")} hint={t("What's affected, and when people can expect news. Plain text.")} message={errors.body}>
          <Textarea id="announcement-body" value={body} maxLength={4000} onChange={(e) => setBody(e.target.value)} {...invalidProps("announcement-body", errors.body)} />
        </FormRow>
      </FormSection>
      <FormSection title={t("When it shows")} icon={CalendarClock} className="sm:grid-cols-2">
        <FormRow id="announcement-from" label={t("Show from")} hint={t("Empty is now.")} message={errors.showFrom}>
          <Input id="announcement-from" type="datetime-local" value={from} onChange={(e) => setFrom(e.target.value)} {...invalidProps("announcement-from", errors.showFrom)} />
        </FormRow>
        <FormRow id="announcement-until" label={t("Show until")} hint={t("Empty is until you end it.")} message={errors.showUntil}>
          <Input id="announcement-until" type="datetime-local" value={until} onChange={(e) => setUntil(e.target.value)} {...invalidProps("announcement-until", errors.showUntil)} />
        </FormRow>
      </FormSection>
      {problem && (
        <FormAlert>
          {problem}
        </FormAlert>
      )}
      <FormActions>
        <Button type="submit" disabled={save.isPending}>
          {save.isPending ? t("Saving…") : t("Save")}
        </Button>
        <Button type="button" variant="outline" onClick={onDone}>
          {t("Cancel")}
        </Button>
      </FormActions>
    </form>
  );
}

const stateLabels = { "Shown now": t("Shown now"), Scheduled: t("Scheduled"), Over: t("Over") } satisfies Record<ReturnType<typeof announcementState>, string>;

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
    if (await confirmAction({ title: t("Delete “{title}”?", { title: a.title }), description: t("It disappears from everyone's pages and from this list."), action: t("Delete announcement") })) {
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
      <TableCell>{a.audience === "Staff" ? t("Staff") : t("Everyone")}</TableCell>
      <TableCell>
        {stateLabels[state]}
        <span className="block text-xs text-muted-foreground">
          {formatDateTime(a.showFrom)} – {a.showUntil ? formatDateTime(a.showUntil) : t("until ended")}
        </span>
      </TableCell>
      <TableCell>
        <div className="flex flex-wrap justify-end gap-2">
          {state === "Shown now" && (
            <Button size="sm" variant="outline" disabled={busy} onClick={end} aria-label={t("End {title}", { title: a.title })}>
              {t("End now")}
            </Button>
          )}
          <Button size="sm" variant="outline" disabled={busy} onClick={onEdit} aria-label={t("Edit {title}", { title: a.title })}>
            {t("Edit")}
          </Button>
          <Button size="sm" variant="outline" disabled={busy} onClick={() => void askToDelete()} aria-label={t("Delete {title}", { title: a.title })}>
            {t("Delete")}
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
            {t("Announcements")} <HelpLink topic="announcements" />
          </PageTitle>
          <p className="text-sm text-muted-foreground">{t("Outages, planned maintenance and other news, shown at the top of every page while they last.")}</p>
        </div>
        {editing === null && (
          <Button className="shrink-0" onClick={() => setEditing("new")}>
            {t("New announcement")}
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
        <EmptyState icon={Megaphone}>{t("No announcements yet.")}</EmptyState>
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>{t("Title")}</TableHead>
              <TableHead>{t("Kind")}</TableHead>
              <TableHead>{t("For|audience")}</TableHead>
              <TableHead>{t("Shown|when")}</TableHead>
              <TableHead>
                <span className="sr-only">{t("Actions")}</span>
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
