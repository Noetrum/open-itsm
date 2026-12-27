import { useNavigate } from "@tanstack/react-router";
import { ApiError } from "@/api/client";
import { fieldErrors } from "@/api/problems";
import { useDeleteSlaCalendar, useSaveSlaCalendar, useSlaCalendar, type SlaCalendar } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { CalendarForm } from "@/sla/CalendarForm";

function generalError(error: unknown): string | undefined {
  if (!(error instanceof ApiError)) return error instanceof Error ? error.message : undefined;
  if (error.status === 412) return "Someone else changed this calendar. Reload it to see their changes, then save again.";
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
        <h1 className="text-xl font-semibold">{existing ? existing.calendar.name : "New calendar"}</h1>
        {existing && (
          <Button
            variant="outline"
            disabled={remove.isPending}
            onClick={() => {
              if (!window.confirm(`Delete calendar '${existing.calendar.key}'? Calendars used by policies or timers can't be deleted.`)) return;
              remove.mutate({ key: existing.calendar.key, etag: existing.etag }, { onSuccess: () => void navigate({ to: "/sla" }) });
            }}
          >
            Delete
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
  if (calendar.isPending) return <p role="status" className="text-muted-foreground">Loading…</p>;
  if (calendar.isError) {
    return (
      <p role="alert" className="text-destructive">
        {calendar.error.message}
      </p>
    );
  }
  // Keyed by ETag so a reload after a conflict starts from the saved calendar.
  return <Editor key={calendar.data.etag ?? calendarKey} existing={calendar.data} />;
}
