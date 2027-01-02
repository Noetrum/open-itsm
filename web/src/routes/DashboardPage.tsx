import { useMemo, useState } from "react";
import { useMe, useTypes, useWorkItemReport, type WorkItemReport } from "@/api/queries";
import { Card, CardTitle } from "@/components/ui/card";
import { DailyChart } from "@/reports/DailyChart";
import { HomePageButton } from "@/reports/HomePageButton";
import { countLabel, formatHours, formatPercent, listMatchesReport, openItemsFilter, lastDays, timerLabel, type OpenFilter } from "@/reports/reportModel";
import { TimeSpent } from "@/time/TimeSpent";
import { Satisfaction } from "@/surveys/Satisfaction";
import { PageTitle } from "@/components/ui/PageTitle";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { Select } from "@/components/ui/input";
import { cn } from "@/lib/utils";
import { Link } from "@tanstack/react-router";
import { t } from "@/i18n/i18n";

type Count = WorkItemReport["openByState"][number];
type SlaCounts = NonNullable<WorkItemReport["sla"]>[number];

function Tile({ label, value, hint, filter }: { label: string; value: string; hint?: string; filter?: string }) {
  return (
    <Card className={cn("relative grid content-start gap-1", filter && "transition-colors focus-within:border-primary hover:border-primary")}>
      <p className="text-sm text-muted-foreground">{label}</p>
      <p className="text-3xl font-semibold tabular-nums">
        {filter ? (
          <Link to="/work-items" search={{ filter }} aria-label={t("{label}: {value}, show them", { label, value })} className="after:absolute after:inset-0">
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
        <p className="text-sm text-muted-foreground">{t("Nothing open.")}</p>
      ) : (
        <ul className="grid gap-2">
          {counts.map((c) => {
            const filter = filterFor?.(c.key);
            return (
              <li key={c.key} className="grid grid-cols-[7rem_1fr_3rem] items-center gap-2 text-sm">
                {filter ? (
                  <Link to="/work-items" search={{ filter }} title={label(c.key)} className="truncate text-primary underline-offset-4 hover:underline">
                    {label(c.key)}
                  </Link>
                ) : (
                  <span className="truncate" title={label(c.key)}>{label(c.key)}</span>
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
      <CardTitle>{t("SLA targets met")}</CardTitle>
      <p className="text-xs text-muted-foreground">{t("Items created in the last {days} days that have an SLA.", { days })}</p>
      {sla === null ? (
        <p className="text-sm text-muted-foreground">{t("Too many items to count. Choose a type or a shorter period.")}</p>
      ) : sla.length === 0 ? (
        <p className="text-sm text-muted-foreground">{t("No items with an SLA in this period.")}</p>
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
                {t("{met} in time, {missed} missed, {running} in progress", { met: s.metInTime, missed: s.missed, running: s.inProgress })}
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
  { key: "", label: t("All types") },
  { key: "incident", label: t("Incidents") },
  { key: "service_request", label: t("Service requests") },
  { key: "problem", label: t("Problems") },
  { key: "change", label: t("Changes") },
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
  const typeNames = useMemo(() => new Map((types.data ?? []).map((type) => [type.key, type.name])), [types.data]);

  return (
    <section className="grid gap-4">
      <div className="flex flex-wrap items-end justify-between gap-4">
        <div>
          <PageTitle>{t("Dashboard")}</PageTitle>
          <p className="text-sm text-muted-foreground">{t("Work items you can report on: your groups' for team leads, everything for desk managers.")}</p>
        </div>
        <div className="flex flex-wrap items-end gap-3">
          <HomePageButton page="Overview" dashboardId={null} />
          <label className="grid gap-1.5 text-sm font-semibold text-label">
            {t("Type")}
            <Select value={coreType} onChange={(e) => setCoreType(e.target.value)}>
              {coreTypes.map((type) => (
                <option key={type.key} value={type.key}>
                  {type.label}
                </option>
              ))}
            </Select>
          </label>
          <label className="grid gap-1.5 text-sm font-semibold text-label">
            {t("Period")}
            <Select value={days} onChange={(e) => setDays(Number(e.target.value))}>
              {[7, 30, 90].map((count) => (
                <option key={count} value={count}>
                  {lastDays(count)}
                </option>
              ))}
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
            <Tile label={t("Open|tickets")} value={String(report.data.open)} hint={t("Not yet resolved or closed")} filter={filterFor()} />
            <Tile
              label={t("Overdue|tickets")}
              value={String(overdue(report.data.openSla, "Resolution") ?? "—")}
              hint={t("Open past the resolution target; {count} past the response target", { count: overdue(report.data.openSla, "Response") ?? "—" })}
            />
            <Tile label={t("Mean age of open items")} value={formatHours(report.data.meanOpenAgeHours)} />
            <Tile label={t("Resolved in {days} days", { days })} value={String(report.data.resolved)} />
            <Tile label={t("Mean time to resolve")} value={formatHours(report.data.meanHoursToResolve)} hint={t("Of items resolved in {days} days", { days })} />
          </div>
          <Card className="grid gap-3">
            <CardTitle>{t("Created and resolved per day")}</CardTitle>
            <DailyChart daily={report.data.daily} />
          </Card>
          <div className="grid gap-4 md:grid-cols-2">
            <SlaAttainment sla={report.data.sla} days={days} />
            <Breakdown title={t("Open by age")} counts={report.data.openByAge} label={(k) => countLabel("age", k, typeNames)} />
          </div>
          <TimeSpent time={report.data.time} days={days} typeLabel={(k) => countLabel("type", k, typeNames)} />
          <Satisfaction satisfaction={report.data.satisfaction} coreType={coreType} days={days} />
          <div className="grid gap-4 md:grid-cols-3">
            <Breakdown title={t("Open by state")} counts={report.data.openByState} label={(k) => countLabel("state", k, typeNames)} filterFor={(k) => filterFor({ state: k })} />
            <Breakdown title={t("Open by priority")} counts={report.data.openByPriority} label={(k) => countLabel("priority", k, typeNames)} filterFor={(k) => filterFor({ priority: k })} />
            <Breakdown title={t("Open by type")} counts={report.data.openByCoreType} label={(k) => countLabel("type", k, typeNames)} filterFor={(k) => filterFor({ coreType: k })} />
          </div>
        </>
      )}
    </section>
  );
}
