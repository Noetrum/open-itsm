import { Link } from "@tanstack/react-router";
import { useSlaCalendars, useSlaPolicies } from "@/api/queries";
import { formatMinutes } from "@/sla/slaModel";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { HelpLink } from "@/help/HelpLink";
import { useTypeName } from "@/workItems/useTypeNames";

const linkButton = "inline-flex h-9 items-center rounded-md bg-primary px-4 text-sm font-medium text-primary-foreground";

export function SlaPage() {
  const calendars = useSlaCalendars();
  const policies = useSlaPolicies();
  const typeName = useTypeName();
  const calendarNames = new Map((calendars.data ?? []).map((c) => [c.key, c.name]));

  return (
    <section className="grid gap-8">
      <div>
        <h1 className="text-xl font-semibold">Service levels <HelpLink topic="serviceLevels" /></h1>
        <p className="text-sm text-muted-foreground">
          When a work item is created, the first enabled policy that applies starts its response and resolution timers, measured in business time.
        </p>
      </div>

      <div className="grid gap-3">
        <div className="flex items-end justify-between gap-4">
          <h2 className="font-semibold">Policies</h2>
          <Link to="/sla/policies/new" className={linkButton}>
            New policy
          </Link>
        </div>
        {policies.isPending ? (
          <p role="status" className="text-muted-foreground">Loading…</p>
        ) : policies.isError ? (
          <p role="alert" className="text-destructive">
            {policies.error.message}
          </p>
        ) : policies.data.length === 0 ? (
          <p className="text-sm text-muted-foreground">No SLA policies yet.</p>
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
          <h2 className="font-semibold">Business-hours calendars</h2>
          <Link to="/sla/calendars/new" className={linkButton}>
            New calendar
          </Link>
        </div>
        {calendars.isPending ? (
          <p role="status" className="text-muted-foreground">Loading…</p>
        ) : calendars.isError ? (
          <p role="alert" className="text-destructive">
            {calendars.error.message}
          </p>
        ) : calendars.data.length === 0 ? (
          <p className="text-sm text-muted-foreground">No calendars yet. Create one before adding policies.</p>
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
