import { useMemo, useState } from "react";
import { useMe, useTypes, useWorkItemReport, type WorkItemReport } from "@/api/queries";
import { Card, CardTitle } from "@/components/ui/card";
import { DailyChart } from "@/reports/DailyChart";
import { HomePageButton } from "@/reports/HomePageButton";
import { countLabel, formatHours, formatPercent, listMatchesReport, openItemsFilter, timerLabel, type OpenFilter } from "@/reports/reportModel";
import { TimeSpent } from "@/time/TimeSpent";
import { Satisfaction } from "@/surveys/Satisfaction";
import { PageTitle } from "@/components/ui/PageTitle";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { Select } from "@/components/ui/input";
import { cn } from "@/lib/utils";
import { Link } from "@tanstack/react-router";

type Count = WorkItemReport["openByState"][number];
type SlaCounts = NonNullable<WorkItemReport["sla"]>[number];

function Tile({ label, value, hint, filter }: { label: string; value: string; hint?: string; filter?: string }) {
  return (
    <Card className={cn("relative grid content-start gap-1", filter && "transition-colors focus-within:border-primary hover:border-primary")}>
      <p className="text-sm text-muted-foreground">{label}</p>
      <p className="text-3xl font-semibold tabular-nums">
        {filter ? (
          <Link to="/work-items" search={{ filter }} aria-label={`${label}: ${value}, show them`} className="after:absolute after:inset-0">
            {value}
          </Link>
        ) : (
          value
        )}
      </p>
      {hint && <p className="text-xs text-muted-foreground">{hint}</p>}
    </Card>
  );
}

/** One measure per row: a thin bar from a shared zero, with its value as text beside it. */
function Breakdown({ title, counts, label, filterFor }: { title: string; counts: readonly Count[]; label: (key: string) => string; filterFor?: (key: string) => string | undefined }) {
  const max = Math.max(1, ...counts.map((c) => c.count));
  return (
    <Card className="grid content-start gap-3">
      <CardTitle>{title}</CardTitle>
      {counts.length === 0 ? (
        <p className="text-sm text-muted-foreground">Nothing open.</p>
      ) : (
        <ul className="grid gap-2">
          {counts.map((c) => {
            const filter = filterFor?.(c.key);
            return (
              <li key={c.key} className="grid grid-cols-[7rem_1fr_3rem] items-center gap-2 text-sm">
                {filter ? (
                  <Link to="/work-items" search={{ filter }} className="truncate text-primary underline-offset-4 hover:underline">
                    {label(c.key)}
                  </Link>
                ) : (
                  <span className="truncate">{label(c.key)}</span>
                )}
                <span className="h-2.5 rounded-r bg-muted">
                  <span className="block h-full rounded-r bg-series-1" style={{ width: `${(c.count / max) * 100}%` }} />
                </span>
                <span className="text-right tabular-nums">{c.count}</span>
              </li>
            );
          })}
        </ul>
      )}
    </Card>
  );
}

/** Per SLA timer: the share met in time as a bar, with the counts behind it as text. */
function SlaAttainment({ sla, days }: { sla: readonly SlaCounts[] | null; days: number }) {
  return (
    <Card className="grid content-start gap-3">
      <CardTitle>SLA targets met</CardTitle>
      <p className="text-xs text-muted-foreground">Items created in the last {days} days that have an SLA.</p>
      {sla === null ? (
        <p className="text-sm text-muted-foreground">Too many items to count. Choose a type or a shorter period.</p>
      ) : sla.length === 0 ? (
        <p className="text-sm text-muted-foreground">No items with an SLA in this period.</p>
      ) : (
        <ul className="grid gap-3">
          {sla.map((s) => (
            <li key={s.timer} className="grid gap-1 text-sm">
              <div className="flex items-baseline justify-between gap-2">
                <span>{timerLabel(s.timer)}</span>
                <span className="text-lg font-semibold tabular-nums">{formatPercent(s.attainmentPercent)}</span>
              </div>
              <span className="h-2.5 rounded-r bg-muted" aria-hidden="true">
                <span className="block h-full rounded-r bg-series-1" style={{ width: `${s.attainmentPercent ?? 0}%` }} />
              </span>
              <span className="text-xs text-muted-foreground">
                {s.metInTime} in time, {s.missed} missed, {s.inProgress} in progress
              </span>
            </li>
          ))}
        </ul>
      )}
    </Card>
  );
}

function overdue(openSla: readonly SlaCounts[] | null, timer: string): number | null {
  return openSla === null ? null : (openSla.find((s) => s.timer === timer)?.overdue ?? 0);
}

const coreTypes = [
  { key: "", label: "All types" },
  { key: "incident", label: "Incidents" },
  { key: "service_request", label: "Service requests" },
  { key: "problem", label: "Problems" },
  { key: "change", label: "Changes" },
];

/** Counts within the reader's reports.read scope: open work and its age, SLA results, flow per day, and time to resolve. */
export function DashboardPage() {
  const [coreType, setCoreType] = useState("");
  const [days, setDays] = useState(30);
  const report = useWorkItemReport(coreType, days);
  const types = useTypes();
  const me = useMe();
  // Undefined where the list could show a different set of items than the ones counted.
  const filterFor = (narrow: OpenFilter = {}) => (listMatchesReport(me.data) ? openItemsFilter({ coreType, ...narrow }) : undefined);
  const typeNames = useMemo(() => new Map((types.data ?? []).map((t) => [t.key, t.name])), [types.data]);

  return (
    <section className="grid gap-4">
      <div className="flex flex-wrap items-end justify-between gap-4">
        <div>
          <PageTitle>Dashboard</PageTitle>
          <p className="text-sm text-muted-foreground">Work items you can report on: your groups&apos; for team leads, everything for desk managers.</p>
        </div>
        <div className="flex flex-wrap items-end gap-3">
          <HomePageButton page="Overview" dashboardId={null} />
          <label className="grid gap-1.5 text-sm font-semibold text-label">
            Type
            <Select value={coreType} onChange={(e) => setCoreType(e.target.value)}>
              {coreTypes.map((t) => (
                <option key={t.key} value={t.key}>
                  {t.label}
                </option>
              ))}
            </Select>
          </label>
          <label className="grid gap-1.5 text-sm font-semibold text-label">
            Period
            <Select value={days} onChange={(e) => setDays(Number(e.target.value))}>
              <option value={7}>Last 7 days</option>
              <option value={30}>Last 30 days</option>
              <option value={90}>Last 90 days</option>
            </Select>
          </label>
        </div>
      </div>
      {report.isPending ? (
        <Loading />
      ) : report.isError ? (
        <ErrorMessage onRetry={() => void report.refetch()}>{report.error.message}</ErrorMessage>
      ) : (
        <>
          <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-5">
            <Tile label="Open" value={String(report.data.open)} hint="Not yet resolved or closed" filter={filterFor()} />
            <Tile
              label="Overdue"
              value={String(overdue(report.data.openSla, "Resolution") ?? "—")}
              hint={`Open past the resolution target; ${overdue(report.data.openSla, "Response") ?? "—"} past the response target`}
            />
            <Tile label="Mean age of open items" value={formatHours(report.data.meanOpenAgeHours)} />
            <Tile label={`Resolved in ${days} days`} value={String(report.data.resolved)} />
            <Tile label="Mean time to resolve" value={formatHours(report.data.meanHoursToResolve)} hint={`Of items resolved in ${days} days`} />
          </div>
          <Card className="grid gap-3">
            <CardTitle>Created and resolved per day</CardTitle>
            <DailyChart daily={report.data.daily} />
          </Card>
          <div className="grid gap-4 md:grid-cols-2">
            <SlaAttainment sla={report.data.sla} days={days} />
            <Breakdown title="Open by age" counts={report.data.openByAge} label={(k) => countLabel("age", k, typeNames)} />
          </div>
          <TimeSpent time={report.data.time} days={days} typeLabel={(k) => countLabel("type", k, typeNames)} />
          <Satisfaction satisfaction={report.data.satisfaction} coreType={coreType} days={days} />
          <div className="grid gap-4 md:grid-cols-3">
            <Breakdown title="Open by state" counts={report.data.openByState} label={(k) => countLabel("state", k, typeNames)} filterFor={(k) => filterFor({ state: k })} />
            <Breakdown title="Open by priority" counts={report.data.openByPriority} label={(k) => countLabel("priority", k, typeNames)} filterFor={(k) => filterFor({ priority: k })} />
            <Breakdown title="Open by type" counts={report.data.openByCoreType} label={(k) => countLabel("type", k, typeNames)} filterFor={(k) => filterFor({ coreType: k })} />
          </div>
        </>
      )}
    </section>
  );
}
