import { displayItil } from "@/workItems/itilModel";
import { Link } from "@tanstack/react-router";
import { useEffect, useState } from "react";
import { useMe, useType, useWorkItems } from "@/api/queries";
import type { WorkItem } from "@/api/client";
import { addDays, calendarFilter, changesOn, daysFrom, overlapCounts, spans, startOfWeek, type CalendarChange } from "@/changes/changeCalendar";
import { Button, buttonVariants } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { canReadReleases } from "@/releases/releaseModel";
import { canCreate } from "@/workItems/creatableTypes";
import { PageTitle } from "@/components/ui/PageTitle";
import { EmptyState, ErrorMessage, Loading } from "@/components/ui/states";
import { Select } from "@/components/ui/input";
import { CalendarDays } from "lucide-react";
import { locale, plural, shipped, t } from "@/i18n/i18n";

/** Pages of 50 fetched for one view; more than this many changes in a range is reported rather than loaded. */
const maxPages = 4;

const dayFormat = new Intl.DateTimeFormat(locale(), { weekday: "long", month: "short", day: "numeric" });
const timeFormat = new Intl.DateTimeFormat(locale(), { timeStyle: "short" });
const dateTimeFormat = new Intl.DateTimeFormat(locale(), { month: "short", day: "numeric", hour: "numeric", minute: "2-digit" });

type Entry = CalendarChange & { item: WorkItem };

function toEntries(items: readonly WorkItem[]): Entry[] {
  return items.flatMap((item) =>
    item.itil.plannedStartAt && item.itil.plannedEndAt ? [{ id: item.id, start: new Date(item.itil.plannedStartAt), end: new Date(item.itil.plannedEndAt), item }] : [],
  );
}

function Window({ entry, day }: { entry: Entry; day: Date }) {
  const { fromEarlier, intoLater } = spans(entry, day);
  const start = fromEarlier ? t("from {when}", { when: dateTimeFormat.format(entry.start) }) : timeFormat.format(entry.start);
  const end = intoLater ? t("until {when}", { when: dateTimeFormat.format(entry.end) }) : timeFormat.format(entry.end);
  return (
    <span className="whitespace-nowrap text-sm tabular-nums text-muted-foreground">
      {start} – {end}
    </span>
  );
}

/** Changes by planned window, a week or four at a time, with overlapping windows flagged. */
export function ChangeCalendarPage() {
  const [weekStart, setWeekStart] = useState(() => startOfWeek(new Date()));
  const me = useMe();
  // The change type's own labels, as administrators can rename them.
  const fields = useType("change").data?.coreFields;
  const changeType = fields?.find((f) => f.path === "changeType");
  const riskLevels = fields?.find((f) => f.path === "risk")?.levels;
  const riskOf = (risk: number | null) => (risk === null ? null : t("{level} risk", { level: shipped(riskLevels?.find((l) => l.value === risk)?.label ?? String(risk)) }));
  const [weeks, setWeeks] = useState(1);
  const end = addDays(weekStart, weeks * 7);
  const changes = useWorkItems(calendarFilter(weekStart, end));
  const pages = changes.data?.pages.length ?? 0;
  const { hasNextPage, isFetchingNextPage, isFetchNextPageError, fetchNextPage } = changes;

  // Stops at a failed page: retrying it here would loop, since the failure leaves every condition unchanged.
  useEffect(() => {
    if (hasNextPage && !isFetchingNextPage && !isFetchNextPageError && pages < maxPages) void fetchNextPage();
  }, [hasNextPage, isFetchingNextPage, isFetchNextPageError, pages, fetchNextPage]);

  const entries = toEntries(changes.data?.pages.flatMap((p) => p.items) ?? []);
  const overlaps = overlapCounts(entries);
  const truncated = hasNextPage && pages >= maxPages;

  return (
    <section className="grid gap-4">
      <div className="flex flex-wrap items-end justify-between gap-4">
        <PageTitle>{t("Change calendar")}</PageTitle>
        <div className="flex flex-wrap items-end gap-2">
          <label className="grid gap-1.5 text-sm font-semibold text-label">
            {t("Show")}
            <Select value={weeks} onChange={(e) => setWeeks(Number(e.target.value))}>
              <option value={1}>{plural(1, "{count} week", "{count} weeks")}</option>
              <option value={4}>{plural(4, "{count} week", "{count} weeks")}</option>
            </Select>
          </label>
          <Button variant="outline" onClick={() => setWeekStart(addDays(weekStart, -7 * weeks))}>
            {t("Previous")}
          </Button>
          <Button variant="outline" onClick={() => setWeekStart(startOfWeek(new Date()))}>
            {t("This week")}
          </Button>
          <Button variant="outline" onClick={() => setWeekStart(addDays(weekStart, 7 * weeks))}>
            {t("Next")}
          </Button>
          {canReadReleases(me.data) && (
            <Link to="/releases" className={buttonVariants({ variant: "outline" })}>
              {t("Releases")}
            </Link>
          )}
          {canCreate(me.data) && (
            <Link to="/work-items/new" search={{ type: "change" }} className={buttonVariants()}>
              {t("New change")}
            </Link>
          )}
        </div>
      </div>
      <p className="text-sm text-muted-foreground">
        {t("Changes with a planned start and end between {from} and {until}, as far as you can see them.", { from: dayFormat.format(weekStart), until: dayFormat.format(addDays(end, -1)) })}
      </p>
      {changes.isError ? (
        <ErrorMessage onRetry={() => void changes.refetch()}>{changes.error.message}</ErrorMessage>
      ) : changes.isPending ? (
        <Loading />
      ) : (
        <>
          {isFetchNextPageError && (
            <p role="alert" className="text-sm text-destructive">
              {t("Some changes in this range couldn't be loaded. Reload the page to try again.")}
            </p>
          )}
          {truncated && !isFetchNextPageError && (
            <p role="status" className="rounded-md border border-amber-300 bg-amber-50 p-3 text-sm text-amber-900">
              {t("Showing the first {count} changes in this range. Choose a shorter range to see them all.", { count: entries.length })}
            </p>
          )}
          {entries.length === 0 && <EmptyState icon={CalendarDays}>{t("No changes are planned in this range.")}</EmptyState>}
          <ol className="grid gap-3">
            {daysFrom(weekStart, weeks * 7).map((day) => {
              const today = changesOn(entries, day);
              if (today.length === 0 && weeks > 1) return null;
              return (
                <li key={day.toISOString()}>
                  <Card className="grid gap-2">
                    <h2 className="font-medium">{dayFormat.format(day)}</h2>
                    {today.length === 0 ? (
                      <p className="text-sm text-muted-foreground">{t("No changes")}</p>
                    ) : (
                      <ul className="grid gap-2">
                        {today.map((entry) => {
                          const others = overlaps.get(entry.id) ?? 0;
                          const { item } = entry;
                          return (
                            <li key={entry.id} className="flex flex-wrap items-baseline gap-x-3 gap-y-1">
                              <Window entry={entry} day={day} />
                              <Link to="/work-items/$id" params={{ id: item.id }} className="font-mono text-sm text-primary underline-offset-4 hover:underline">
                                {item.number}
                              </Link>
                              <span className="min-w-0 break-words font-medium">{item.title}</span>
                              <span className="text-sm text-muted-foreground">
                                {[shipped(item.statusLabel), changeType ? displayItil(changeType, item.itil.changeType) : item.itil.changeType, riskOf(item.itil.risk)].filter(Boolean).join(" · ")}
                              </span>
                              {others > 0 && (
                                <span className="rounded-full bg-amber-100 px-2 py-0.5 text-xs font-medium text-amber-900">
                                  {plural(others, "Overlaps {count} other change", "Overlaps {count} other changes")}
                                </span>
                              )}
                            </li>
                          );
                        })}
                      </ul>
                    )}
                  </Card>
                </li>
              );
            })}
          </ol>
        </>
      )}
    </section>
  );
}
