import { Users } from "lucide-react";
import { FormSection } from "@/forms/FormSection";
import { Link, useNavigate } from "@tanstack/react-router";
import { useState } from "react";
import { ApiError } from "@/api/client";
import { fieldErrors } from "@/api/problems";
import { useDeleteRecurringTicket, useRecurringTicket, useSaveRecurringTicket, useType, type RecurringTicket } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Card, CardTitle } from "@/components/ui/card";
import { confirmAction } from "@/components/ui/confirm";
import { Input } from "@/components/ui/input";
import { PageHeader } from "@/components/ui/PageHeader";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { FormRow } from "@/forms/FormRow";
import { toCreateRequest, type FormRecord } from "@/forms/formRules";
import { invalidProps } from "@/forms/invalidProps";
import { MetadataForm } from "@/forms/MetadataForm";
import { useUnsavedWarning } from "@/forms/useUnsavedWarning";
import { formatDateTime } from "@/lib/dates";
import { localZone } from "@/lib/timeZones";
import { RecurrenceInput } from "@/recurring/RecurrenceInput";
import { defaultRecurrence } from "@/recurring/recurringModel";
import { AssignmentInput, type Assignment } from "@/workItems/AssignmentInput";
import { createFormFields, type ItilValues } from "@/workItems/itilModel";
import { PersonPicker, type PickedPerson } from "@/workItems/PersonPicker";
import { TypeSelect } from "@/workItems/TypeSelect";
import { t } from "@/i18n/i18n";

function problemOf(error: Error | null): string | undefined {
  if (error === null) return undefined;
  if (error instanceof ApiError && error.status === 412) return t("Someone else changed this recurring ticket. Reload the page to see their change, then save again.");
  return Object.keys(fieldErrors(error)).length === 0 ? error.message : fieldErrors(error).ticket;
}

/** Set beside the ticket form, or not offered at all. */
const notInForm: readonly string[] = ["typeKey", "title", "description", "priority", "ext", "requesterId", "assignmentGroupId", "assigneeId"];

/** Splits a saved request into what the ticket form edits. */
function startOf({ ticket }: RecurringTicket): { record: FormRecord; itil: ItilValues } {
  return {
    record: { typeKey: ticket.typeKey ?? "", title: ticket.title ?? "", description: ticket.description ?? "", priority: ticket.priority ?? 3, ext: { ...ticket.ext } },
    itil: Object.fromEntries(Object.entries(ticket).filter(([path, value]) => value !== null && !notInForm.includes(path))) as ItilValues,
  };
}

function Editor({ existing }: { existing?: RecurringTicket }) {
  const navigate = useNavigate();
  const save = useSaveRecurringTicket();
  const remove = useDeleteRecurringTicket();
  // The version shown when the form opened: a refetch mustn't pair these values with a newer one.
  const [version] = useState(existing && { id: existing.id, etag: existing.etag });
  const [start] = useState(() => existing && startOf(existing));
  const [typeKey, setTypeKey] = useState(existing?.ticket.typeKey ?? "incident");
  const type = useType(typeKey);
  const [name, setName] = useState(existing?.name ?? "");
  const [isEnabled, setIsEnabled] = useState(existing?.isEnabled ?? true);
  const [recurrence, setRecurrence] = useState(() => existing?.recurrence ?? defaultRecurrence(localZone()));
  const [skipWhileOpen, setSkipWhileOpen] = useState(existing?.skipWhileOpen ?? false);
  const [dueAfterDays, setDueAfterDays] = useState(existing?.dueAfterDays?.toString() ?? "");
  const [requester, setRequester] = useState<PickedPerson | null>(existing?.requester ?? null);
  const [assignment, setAssignment] = useState<Assignment>({ groupId: existing?.ticket.assignmentGroupId ?? null, assigneeId: existing?.ticket.assigneeId ?? null });
  const [dirty, setDirty] = useState(false);
  useUnsavedWarning(dirty);

  const errors = fieldErrors(save.error);
  const problem = problemOf(save.error) ?? problemOf(remove.error);
  const hasDueDate = type.data?.coreFields.some((f) => f.path === "dueAt") ?? false;

  const submit = (record: FormRecord, itil: ItilValues) =>
    save.mutate(
      {
        request: {
          name,
          isEnabled,
          recurrence,
          skipWhileOpen,
          dueAfterDays: hasDueDate && dueAfterDays !== "" ? Number(dueAfterDays) : null,
          ticket: { ...toCreateRequest(record, itil), requesterId: requester?.id ?? null, assignmentGroupId: assignment.groupId, assigneeId: assignment.assigneeId },
        },
        existing: version,
      },
      { onSuccess: () => void navigate({ to: "/recurring-tickets", ignoreBlocker: true }) },
    );

  const askToDelete = async () => {
    if (!version || !(await confirmAction({ title: t("Delete “{name}”?", { name: existing?.name ?? "" }), description: t("No more tickets are created. Those it created stay."), action: t("Delete recurring ticket") }))) return;
    remove.mutate(version, { onSuccess: () => void navigate({ to: "/recurring-tickets", ignoreBlocker: true }) });
  };

  return (
    <section className="mx-auto grid max-w-3xl gap-4">
      <PageHeader
        back={
          <Link to="/recurring-tickets" className="text-sm text-muted-foreground underline-offset-4 hover:underline">
            {t("← Recurring tickets")}
          </Link>
        }
        title={existing?.name ?? t("New recurring ticket")}
        actions={
          existing && (
            <Button variant="destructive-outline" disabled={remove.isPending} onClick={() => void askToDelete()}>
              {t("Delete")}
            </Button>
          )
        }
      />
      {existing?.nextRunAt && <p className="text-sm text-muted-foreground">{t("Next ticket: {time}", { time: formatDateTime(existing.nextRunAt) })}</p>}
      {problem && (
        <p role="alert" className="text-sm text-destructive">
          {problem}
        </p>
      )}
      <div className="grid gap-4" onChange={() => setDirty(true)}>
        <Card className="grid gap-4">
          <CardTitle>{t("When")}</CardTitle>
          <FormRow id="recurring-name" label={t("Name")} required hint={t("For this list. Tickets get the title below.")} message={errors.name}>
            <Input id="recurring-name" value={name} maxLength={100} onChange={(e) => setName(e.target.value)} {...invalidProps("recurring-name", errors.name)} />
          </FormRow>
          <RecurrenceInput value={recurrence} errors={errors} onChange={setRecurrence} />
          <label className="flex items-center gap-2 text-sm">
            <input type="checkbox" checked={skipWhileOpen} onChange={(e) => setSkipWhileOpen(e.target.checked)} />
            {t("Create none while the last one is still open")}
          </label>
          <label className="flex items-center gap-2 text-sm">
            <input type="checkbox" checked={isEnabled} onChange={(e) => setIsEnabled(e.target.checked)} />
            {t("On|enabled")}
          </label>
        </Card>
        <Card className="grid gap-4">
          <CardTitle>{t("Ticket")}</CardTitle>
          <FormRow id="recurring-type" label={t("Type")} message={errors.typeKey}>
            <TypeSelect id="recurring-type" value={typeKey} onChange={setTypeKey} />
          </FormRow>
          <FormRow id="recurring-requester" label={t("Requester")} hint={t("You, when left empty.")} message={errors.requesterId}>
            <PersonPicker id="recurring-requester" value={requester} invalid={errors.requesterId !== undefined} onChange={setRequester} />
          </FormRow>
          {type.isPending ? (
            <Loading />
          ) : type.isError ? (
            <ErrorMessage onRetry={() => void type.refetch()}>{type.error.message}</ErrorMessage>
          ) : (
            <MetadataForm
              key={typeKey}
              typeKey={type.data.key}
              fields={type.data.fields}
              rules={type.data.rules}
              // Dates would be the same on every ticket, and the requester is chosen above.
              coreFields={createFormFields(type.data.coreFields, { portal: false, canReadPeople: false }).filter((f) => f.kind !== "DateTime")}
              allCoreFields={type.data.coreFields}
              initial={start?.record.typeKey === type.data.key ? start : undefined}
              submitting={save.isPending}
              serverErrors={errors}
              submitLabel={t("Save")}
              onSubmit={submit}
            >
              <FormSection title={t("Assignment")} icon={Users}>
                <AssignmentInput value={assignment} errors={errors} onChange={setAssignment} />
              </FormSection>
              {hasDueDate && (
                <FormRow id="recurring-due" label={t("Due after (days)")} hint={t("Empty for no due date.")} message={errors.dueAfterDays}>
                  <Input id="recurring-due" type="number" min={0} max={365} value={dueAfterDays} onChange={(e) => setDueAfterDays(e.target.value)} {...invalidProps("recurring-due", errors.dueAfterDays)} />
                </FormRow>
              )}
            </MetadataForm>
          )}
        </Card>
      </div>
    </section>
  );
}

export function NewRecurringTicketPage() {
  return <Editor />;
}

export function RecurringTicketPage({ id }: { id: string }) {
  const recurring = useRecurringTicket(id);
  if (recurring.isPending) return <Loading />;
  if (recurring.isError) {
    return (
      <ErrorMessage onRetry={() => void recurring.refetch()}>{recurring.error.message}</ErrorMessage>
    );
  }
  return <Editor key={recurring.data.id} existing={recurring.data} />;
}
