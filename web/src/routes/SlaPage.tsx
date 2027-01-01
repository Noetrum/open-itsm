import { CardTitle } from "@/components/ui/card";
import { Link } from "@tanstack/react-router";
import { useSlaCalendars, useSlaPolicies } from "@/api/queries";
import { formatMinutes } from "@/sla/slaModel";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { HelpLink } from "@/help/HelpLink";
import { useTypeName } from "@/workItems/useTypeNames";
import { PageTitle } from "@/components/ui/PageTitle";
import { EmptyState, ErrorMessage, Loading } from "@/components/ui/states";
import { buttonVariants } from "@/components/ui/button";
import { CalendarDays, Gauge } from "lucide-react";

const linkButton = buttonVariants();

export function SlaPage() {
  const calendars = useSlaCalendars();
  const policies = useSlaPolicies();
  const typeName = useTypeName();
  const calendarNames = new Map((calendars.data ?? []).map((c) => [c.key, c.name]));

  return (
    <section className="grid gap-8">
      <div>
        <PageTitle>Service levels <HelpLink topic="serviceLevels" /></PageTitle>
        <p className="text-sm text-muted-foreground">
          When a work item is created, the first enabled policy that applies starts its response and resolution timers, measured in business time.
        </p>
      </div>

      <div className="grid gap-3">
        <div className="flex items-end justify-between gap-4">
          <CardTitle>Policies</CardTitle>
          <Link to="/sla/policies/new" className={linkButton}>
            New policy
          </Link>
        </div>
        {policies.isPending ? (
          <Loading />
        ) : policies.isError ? (
          <ErrorMessage onRetry={() => void policies.refetch()}>{policies.error.message}</ErrorMessage>
        ) : policies.data.length === 0 ? (
          <EmptyState icon={Gauge}>No SLA policies yet.</EmptyState>
        ) : (
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>Order</TableHead>
                <TableHead>Policy</TableHead>
                <TableHead>Type</TableHead>
                <TableHead>Response</TableHead>
                <TableHead>Resolution</TableHead>
                <TableHead>Calendar</TableHead>
                <TableHead>Enabled</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {policies.data.map((policy) => (
                <TableRow key={policy.key}>
                  <TableCell>{policy.order}</TableCell>
                  <TableCell>
                    <Link to="/sla/policies/$key" params={{ key: policy.key }} className="font-medium underline-offset-4 hover:underline">
                      {policy.name}
                    </Link>
                    <div className="font-mono text-xs text-muted-foreground">{policy.key}</div>
                  </TableCell>
                  <TableCell>{typeName(policy.typeKey)}</TableCell>
                  <TableCell>{policy.responseMinutes == null ? "—" : formatMinutes(policy.responseMinutes)}</TableCell>
                  <TableCell>{policy.resolutionMinutes == null ? "—" : formatMinutes(policy.resolutionMinutes)}</TableCell>
                  <TableCell>{calendarNames.get(policy.calendarKey) ?? policy.calendarKey}</TableCell>
                  <TableCell>{policy.isEnabled ? "Yes" : "No"}</TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        )}
      </div>

      <div className="grid gap-3">
        <div className="flex items-end justify-between gap-4">
          <CardTitle>Business-hours calendars</CardTitle>
          <Link to="/sla/calendars/new" className={linkButton}>
            New calendar
          </Link>
        </div>
        {calendars.isPending ? (
          <Loading />
        ) : calendars.isError ? (
          <ErrorMessage onRetry={() => void calendars.refetch()}>{calendars.error.message}</ErrorMessage>
        ) : calendars.data.length === 0 ? (
          <EmptyState icon={CalendarDays}>No calendars yet. Create one before adding policies.</EmptyState>
        ) : (
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>Calendar</TableHead>
                <TableHead>Time zone</TableHead>
                <TableHead>Hours</TableHead>
                <TableHead>Holidays</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {calendars.data.map((calendar) => (
                <TableRow key={calendar.key}>
                  <TableCell>
                    <Link to="/sla/calendars/$key" params={{ key: calendar.key }} className="font-medium underline-offset-4 hover:underline">
                      {calendar.name}
                    </Link>
                    <div className="font-mono text-xs text-muted-foreground">{calendar.key}</div>
                  </TableCell>
                  <TableCell>{calendar.alwaysOpen ? "—" : calendar.timeZone}</TableCell>
                  <TableCell>{calendar.alwaysOpen ? "24x7" : `${calendar.hours.length} intervals a week`}</TableCell>
                  <TableCell>{calendar.holidays.length}</TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        )}
      </div>
    </section>
  );
}
