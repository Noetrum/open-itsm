import { refusal } from "@/i18n/refusals/refusals";
import { Link } from "@tanstack/react-router";
import { CalendarSync } from "lucide-react";
import { useRecurringTickets, type RecurringTicket } from "@/api/queries";
import { Badge } from "@/components/ui/badge";
import { PageTitle } from "@/components/ui/PageTitle";
import { EmptyState, ErrorMessage, Loading } from "@/components/ui/states";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { HelpLink } from "@/help/HelpLink";
import { formatDateTime } from "@/lib/dates";
import { describeRecurrence } from "@/recurring/recurringModel";
import { t } from "@/i18n/i18n";

function LastRun({ recurring: r }: { recurring: RecurringTicket }) {
  if (!r.lastRunAt) return <>{t("Not yet")}</>;
  return (
    <>
      {r.lastProblem ? <span className="text-destructive">{refusal(r.lastProblem)}</span> : !r.lastTicket && t("Created")}
      {r.lastTicket && (
        <Link to="/work-items/$id" params={{ id: r.lastTicket.id }} className="block text-primary underline-offset-4 hover:underline">
          {r.lastTicket.number}
        </Link>
      )}
      <span className="block text-xs text-muted-foreground">{formatDateTime(r.lastRunAt)}</span>
    </>
  );
}

export function RecurringTicketsPage() {
  const recurring = useRecurringTickets();
  return (
    <section className="grid gap-4">
      <div className="flex flex-wrap items-center justify-between gap-4">
        <div>
          <PageTitle>
            {t("Recurring tickets")} <HelpLink topic="recurringTickets" />
          </PageTitle>
          <p className="text-sm text-muted-foreground">{t("Tickets created again and again, such as monthly checks.")}</p>
        </div>
        <Link to="/recurring-tickets/new" className="inline-flex h-9 items-center rounded-md bg-primary px-4 text-sm font-medium text-primary-foreground hover:bg-primary/90">
          {t("New recurring ticket")}
        </Link>
      </div>
      {recurring.isPending ? (
        <Loading />
      ) : recurring.isError ? (
        <ErrorMessage onRetry={() => void recurring.refetch()}>{recurring.error.message}</ErrorMessage>
      ) : recurring.data.length === 0 ? (
        <EmptyState icon={CalendarSync}>{t("No recurring tickets yet.")}</EmptyState>
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>{t("Name")}</TableHead>
              <TableHead>{t("Repeats")}</TableHead>
              <TableHead>{t("Team")}</TableHead>
              <TableHead>{t("Next|run")}</TableHead>
              <TableHead>{t("Last|run")}</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {recurring.data.map((r) => (
              <TableRow key={r.id}>
                <TableCell>
                  <Link to="/recurring-tickets/$id" params={{ id: r.id }} className="font-medium text-primary underline-offset-4 hover:underline">
                    {r.name}
                  </Link>
                </TableCell>
                <TableCell>
                  {describeRecurrence(r.recurrence)}
                  <span className="block text-xs text-muted-foreground">{r.recurrence.timeZone}</span>
                </TableCell>
                <TableCell>{r.assignmentGroup?.name ?? "—"}</TableCell>
                <TableCell>{r.nextRunAt ? formatDateTime(r.nextRunAt) : <Badge>{r.isEnabled ? t("Over") : t("Off")}</Badge>}</TableCell>
                <TableCell>
                  <LastRun recurring={r} />
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      )}
    </section>
  );
}
