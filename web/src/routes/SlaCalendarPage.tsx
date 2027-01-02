import { useNavigate } from "@tanstack/react-router";
import { ApiError } from "@/api/client";
import { fieldErrors } from "@/api/problems";
import { useDeleteSlaCalendar, useSaveSlaCalendar, useSlaCalendar, type SlaCalendar } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { CalendarForm } from "@/sla/CalendarForm";
import { PageTitle } from "@/components/ui/PageTitle";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { confirmAction } from "@/components/ui/confirm";
import { t } from "@/i18n/i18n";

function generalError(error: unknown): string | undefined {
  if (!(error instanceof ApiError)) return error instanceof Error ? error.message : undefined;
  if (error.status === 412) return t("Someone else changed this calendar. Reload it to see their changes, then save again.");
  return Object.keys(fieldErrors(error)).length === 0 ? error.message : undefined;
}

function Editor({ existing }: { existing?: { calendar: SlaCalendar; etag: string | undefined } }) {
  const navigate = useNavigate();
  const save = useSaveSlaCalendar();
  const remove = useDeleteSlaCalendar();
  const general = generalError(save.error) ?? generalError(remove.error);

  return (
    <section className="mx-auto grid max-w-4xl gap-4">
      <div className="flex items-center justify-between gap-4">
        <PageTitle>{existing ? existing.calendar.name : t("New calendar")}</PageTitle>
        {existing && (
          <Button
            variant="destructive-outline"
            disabled={remove.isPending}
            onClick={async () => {
              if (!(await confirmAction({ title: t("Delete calendar '{key}'?", { key: existing.calendar.key }), description: t("Calendars used by policies or timers can't be deleted."), action: t("Delete calendar") }))) return;
              remove.mutate({ key: existing.calendar.key, etag: existing.etag }, { onSuccess: () => void navigate({ to: "/sla" }) });
            }}
          >
            {t("Delete")}
          </Button>
        )}
      </div>
      {general && (
        <p role="alert" className="text-sm text-destructive">
          {general}
        </p>
      )}
      <Card>
        <CalendarForm
          initial={existing?.calendar}
          submitting={save.isPending}
          serverErrors={fieldErrors(save.error)}
          onSubmit={(request) =>
            save.mutate(
              { request, existing: existing && { etag: existing.etag } },
              { onSuccess: (calendar) => void navigate({ to: "/sla/calendars/$key", params: { key: calendar.key } }) },
            )
          }
        />
      </Card>
    </section>
  );
}

export function NewSlaCalendarPage() {
  return <Editor />;
}

export function SlaCalendarPage({ calendarKey }: { calendarKey: string }) {
  const calendar = useSlaCalendar(calendarKey);
  if (calendar.isPending) return <Loading />;
  if (calendar.isError) {
    return (
      <ErrorMessage onRetry={() => void calendar.refetch()}>{calendar.error.message}</ErrorMessage>
    );
  }
  // Keyed by ETag so a reload after a conflict starts from the saved calendar.
  return <Editor key={calendar.data.etag ?? calendarKey} existing={calendar.data} />;
}
