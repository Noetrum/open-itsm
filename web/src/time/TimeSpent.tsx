import type { WorkItemReport } from "@/api/queries";
import { Card } from "@/components/ui/card";
import { formatDuration } from "./duration";

function Bars({ title, rows }: { title: string; rows: { key: string; label: string; minutes: number }[] }) {
  const max = Math.max(1, ...rows.map((r) => r.minutes));
  return (
    <Card className="grid content-start gap-3">
      <h2 className="font-semibold">{title}</h2>
      <ul className="grid gap-2">
        {rows.map((r) => (
          <li key={r.key} className="grid grid-cols-[9rem_1fr_6rem] items-center gap-2 text-sm">
            <span className="truncate" title={r.label}>
              {r.label}
            </span>
            <span className="h-2.5 rounded-r bg-muted" aria-hidden="true">
              <span className="block h-full rounded-r bg-series-1" style={{ width: `${(r.minutes / max) * 100}%` }} />
            </span>
            <span className="text-right tabular-nums">{formatDuration(r.minutes)}</span>
          </li>
        ))}
      </ul>
    </Card>
  );
}

/** Time logged on tickets by team and by type. Left out until anyone logs some. */
export function TimeSpent({ time, days, typeLabel }: { time: WorkItemReport["time"]; days: number; typeLabel: (key: string) => string }) {
  if (time.totalMinutes === 0) return null;
  return (
    <section aria-labelledby="time-spent" className="grid gap-2">
      <p id="time-spent" className="text-sm text-muted-foreground">
        <span className="font-semibold text-foreground">{formatDuration(time.totalMinutes)}</span> logged on tickets in the last {days} days.
      </p>
      <div className="grid gap-4 md:grid-cols-2">
        <Bars title="Time by team" rows={time.byTeam.map((t) => ({ key: t.group?.id ?? "none", label: t.group?.name ?? "No team", minutes: t.minutes }))} />
        <Bars title="Time by type" rows={time.byCoreType.map((t) => ({ key: t.key, label: typeLabel(t.key), minutes: t.minutes }))} />
      </div>
    </section>
  );
}
