import type { WorkItemSla } from "@/api/queries";
import { cn } from "@/lib/utils";
import { formatMinutes, timerState, timerSummary, timerToWatch } from "./slaModel";
import { locale } from "@/i18n/i18n";

const dateFormat = new Intl.DateTimeFormat(locale(), { dateStyle: "medium", timeStyle: "short" });

const toneClasses = {
  ok: "bg-emerald-100 text-emerald-900 dark:bg-emerald-950 dark:text-emerald-200",
  warn: "bg-amber-100 text-amber-900 dark:bg-amber-950 dark:text-amber-200",
  bad: "bg-red-100 text-red-900 dark:bg-red-950 dark:text-red-200",
  done: "bg-muted text-muted-foreground",
} as const;

const barClasses = { ok: "bg-emerald-600", warn: "bg-amber-500", bad: "bg-red-600", done: "bg-muted-foreground" } as const;

/** Unknown timer kinds (the list may grow) are shown by their key. */
const kindLabels: Record<string, string> = { Response: "Response", Resolution: "Resolution" };

/** The timer to watch, for a list. */
export function SlaBadge({ sla }: { sla: WorkItemSla }) {
  const timer = timerToWatch(sla.timers);
  if (!timer) return <>—</>;
  const { label, tone } = timerSummary(timer);
  return <span className={cn("whitespace-nowrap rounded-full px-2 py-0.5 text-xs font-medium", toneClasses[tone])}>{label}</span>;
}

/** A work item's SLA timers: state, business time used against the target, and when it's due or was met. */
export function SlaTimers({ sla }: { sla: WorkItemSla }) {
  if (sla.timers.length === 0) return <p className="text-sm text-muted-foreground">No SLA applies to this item.</p>;

  return (
    <div className="grid gap-3">
      {sla.policyName && <p className="text-xs text-muted-foreground">Policy: {sla.policyName}</p>}
      <ul className="grid gap-4">
        {sla.timers.map((timer) => {
          const state = timerState(timer);
          const used = timer.targetMinutes > 0 ? Math.min(100, (timer.elapsedMinutes / timer.targetMinutes) * 100) : 100;
          const label = kindLabels[timer.kind] ?? timer.kind;
          return (
            <li key={timer.kind} className="grid gap-1.5" aria-label={`${label} SLA`}>
              <div className="flex items-center justify-between gap-2">
                <span className="text-sm font-medium">{label}</span>
                <span className={cn("rounded-full px-2 py-0.5 text-xs font-medium", toneClasses[state.tone])}>{state.label}</span>
              </div>
              <div
                className="h-1.5 overflow-hidden rounded-full bg-muted"
                role="progressbar"
                aria-label={`${label} time used`}
                aria-valuemin={0}
                aria-valuemax={100}
                aria-valuenow={Math.round(used)}
              >
                <div className={cn("h-full", barClasses[state.tone])} style={{ width: `${used}%` }} />
              </div>
              <p className="text-xs text-muted-foreground">
                {formatMinutes(timer.elapsedMinutes)} of {formatMinutes(timer.targetMinutes)} business time
                {timer.status !== "Met" &&
                  (timer.remainingMinutes >= 0 ? ` · ${formatMinutes(timer.remainingMinutes)} left` : ` · overdue by ${formatMinutes(timer.remainingMinutes)}`)}
              </p>
              <p className="text-xs text-muted-foreground">
                {timer.status === "Met" && timer.metAt
                  ? `Met ${dateFormat.format(new Date(timer.metAt))}`
                  : timer.dueAt
                    ? `${timer.isBreached ? "Was due" : "Due"} ${dateFormat.format(new Date(timer.dueAt))}`
                    : timer.status === "Paused"
                      ? "Paused while the item is pending"
                      : null}
                {` · ${timer.calendarName}`}
              </p>
            </li>
          );
        })}
      </ul>
    </div>
  );
}
