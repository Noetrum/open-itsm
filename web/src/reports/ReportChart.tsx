import { Link } from "@tanstack/react-router";
import { useState } from "react";
import { useMe, type ReportDefinition, type ReportFigures } from "@/api/queries";
import { cn } from "@/lib/utils";
import { listMatchesReport } from "./reportModel";
import { axisMax, categoryLabel, colorOf, formatFigure, strokeOf } from "./savedReportModel";

interface ReportChartProps {
  /** Names the chart for people who can't see it. */
  label: string;
  definition: ReportDefinition;
  figures: ReportFigures;
}

const height = 180;
const at = (figures: ReportFigures, index: number) => figures.series.reduce((sum, s) => sum + (s.values[index] ?? 0), 0);

/** The parts of a stacked bar, each giving up the gap that follows it, so the whole stays as long as its total. */
function partsOf(figures: ReportFigures, index: number, max: number) {
  const parts = figures.series.map((series, n) => ({ series, color: colorOf(series, n), value: series.values[index] ?? 0 })).filter((p) => p.value > 0);
  return parts.map((p, n) => ({ key: p.series.key ?? p.series.label, color: p.color, size: `max(1px, calc(${(p.value / max) * 100}% - ${n < parts.length - 1 ? 2 : 0}px))` }));
}

function Legend({ figures, lines }: { figures: ReportFigures; lines: boolean }) {
  if (figures.series.length < 2) return <span />;
  return (
    <ul className="flex flex-wrap gap-x-4 gap-y-1 text-sm" aria-label="Legend">
      {figures.series.map((s, i) => (
        <li key={s.key ?? s.label} className="flex items-center gap-1.5">
          <span aria-hidden="true" className={cn("inline-block rounded-sm", lines ? "h-0.5 w-4" : "size-2.5", colorOf(s, i))} /> {s.label}
        </li>
      ))}
    </ul>
  );
}

function FigureTable({ label, definition, figures }: ReportChartProps) {
  const split = figures.series.length > 1;
  return (
    <div className="max-h-80 overflow-auto" tabIndex={0} role="group" aria-label={`${label}, table`}>
      <table className="w-full text-sm">
        <thead>
          <tr className="text-left text-muted-foreground">
            <th scope="col" className="py-1 font-medium">
              <span className="sr-only">Shown by</span>
            </th>
            {figures.series.map((s) => (
              <th key={s.key ?? s.label} scope="col" className="py-1 pl-3 text-right font-medium">
                {s.label}
              </th>
            ))}
            {split && (
              <th scope="col" className="py-1 pl-3 text-right font-medium">
                Total
              </th>
            )}
          </tr>
        </thead>
        <tbody className="tabular-nums">
          {figures.categories.map((c, i) => (
            <tr key={c.isOther ? "other" : (c.key ?? "none")} className="border-t">
              <th scope="row" className="py-1 text-left font-normal">
                {categoryLabel(c, definition.interval)}
              </th>
              {figures.series.map((s) => (
                <td key={s.key ?? s.label} className="py-1 pl-3 text-right">
                  {formatFigure(definition.measure, s.values[i])}
                </td>
              ))}
              {split && <td className="py-1 pl-3 text-right font-medium">{formatFigure(definition.measure, at(figures, i))}</td>}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

/** What the pointer is on, in words. */
function Tooltip({ definition, figures, index, className, style }: Omit<ReportChartProps, "label"> & { index: number; className?: string; style?: React.CSSProperties }) {
  const category = figures.categories[index];
  if (!category) return null;
  const split = figures.series.length > 1;
  return (
    <div className={cn("pointer-events-none absolute z-10 min-w-36 rounded-md border bg-background px-3 py-2 text-sm shadow-md", className)} style={style} role="status">
      <p className="font-medium">{categoryLabel(category, definition.interval)}</p>
      {figures.series.map((s, i) => (
        <p key={s.key ?? s.label} className="flex items-center gap-1.5 tabular-nums">
          {split && <span aria-hidden="true" className={cn("size-2 rounded-sm", colorOf(s, i))} />}
          <span className="font-medium">{formatFigure(definition.measure, s.values[index])}</span>
          {split && <span className="text-muted-foreground">{s.label}</span>}
        </p>
      ))}
    </div>
  );
}

/** One row per value of a field, each a thin bar from a shared zero with its figure at the end. */
function FieldBars({ definition, figures }: Omit<ReportChartProps, "label">) {
  const [hover, setHover] = useState<number | null>(null);
  // Where the list could show other tickets than those counted, a bar doesn't lead to it.
  const linked = listMatchesReport(useMe().data);
  const totals = figures.categories.map((_, i) => at(figures, i));
  const max = definition.measure === "Rating" ? 5 : Math.max(1, ...totals);
  return (
    <ul className="grid gap-2">
      {figures.categories.map((c, i) => {
        const label = categoryLabel(c, definition.interval);
        return (
          <li key={c.isOther ? "other" : (c.key ?? "none")} className="relative grid grid-cols-[minmax(0,9rem)_1fr_auto] items-center gap-3 text-sm" onMouseEnter={() => setHover(i)} onMouseLeave={() => setHover(null)}>
            {linked && c.filter ? (
              <Link to="/work-items" search={{ filter: c.filter }} title={label} className="truncate text-primary underline-offset-4 hover:underline">
                {label}
              </Link>
            ) : (
              <span className="truncate" title={label}>
                {label}
              </span>
            )}
            <span aria-hidden="true" className="flex h-3 gap-0.5">
              {partsOf(figures, i, max).map((part) => (
                <span key={part.key} className={cn("h-full last:rounded-r", part.color)} style={{ width: part.size }} />
              ))}
            </span>
            <span className="min-w-12 text-right tabular-nums">{formatFigure(definition.measure, definition.measure === "Tickets" ? totals[i] : figures.series[0]?.values[i])}</span>
            {hover === i && figures.series.length > 1 && <Tooltip definition={definition} figures={figures} index={i} className="top-6 left-40" />}
          </li>
        );
      })}
    </ul>
  );
}

/** Columns or lines over time, on one axis from zero. */
function OverTime({ label, definition, figures }: ReportChartProps) {
  const [hover, setHover] = useState<number | null>(null);
  const lines = definition.form === "Lines";
  const count = figures.categories.length;
  const highest = lines ? Math.max(0, ...figures.series.flatMap((s) => s.values.map((v) => v ?? 0))) : Math.max(0, ...figures.categories.map((_, i) => at(figures, i)));
  const max = axisMax(definition.measure, highest);
  const labelEvery = Math.ceil(count / 8);
  const center = (i: number) => ((i + 0.5) / count) * 100;
  const top = (value: number) => (1 - value / max) * 100;

  /** A break where there's nothing to average, rather than a fall to zero. */
  const pathOf = (values: readonly (number | null)[]) =>
    values.map((v, i) => (v === null ? "" : `${i === 0 || values[i - 1] === null ? "M" : "L"}${center(i)} ${top(v)}`)).join("");

  return (
    <div className="flex gap-2">
      <div aria-hidden="true" className="flex flex-col justify-between text-right text-xs whitespace-nowrap text-muted-foreground tabular-nums" style={{ height }}>
        {[max, max / 2, 0].map((tick) => (
          <span key={tick} className="leading-none">
            {tick === 0 ? "0" : formatFigure(definition.measure, tick)}
          </span>
        ))}
      </div>
      <div className="@container relative min-w-0 flex-1">
        <div role="img" aria-label={label} className="relative border-b border-muted-foreground" style={{ height }} onMouseLeave={() => setHover(null)}>
          <span className="absolute inset-x-0 top-0 border-t" />
          <span className="absolute inset-x-0 top-1/2 border-t" />
          <div className="absolute inset-0 flex">
            {figures.categories.map((c, i) => (
              <div key={c.key} className={cn("flex h-full min-w-0 flex-1 items-end justify-center px-px", hover === i && "bg-foreground/5")} onMouseEnter={() => setHover(i)}>
                {!lines && (
                  <div className="flex h-full w-3/4 max-w-6 flex-col-reverse gap-0.5">
                    {partsOf(figures, i, max).map((part) => (
                      <span key={part.key} className={cn("w-full shrink-0 last:rounded-t", part.color)} style={{ height: part.size }} />
                    ))}
                  </div>
                )}
              </div>
            ))}
          </div>
          {lines && (
            <svg viewBox="0 0 100 100" preserveAspectRatio="none" className="pointer-events-none absolute inset-0 size-full overflow-visible">
              {figures.series.map((s, i) => (
                <path key={s.key ?? s.label} d={pathOf(s.values)} fill="none" strokeWidth={2} strokeLinejoin="round" strokeLinecap="round" vectorEffect="non-scaling-stroke" className={strokeOf(s, i)} />
              ))}
            </svg>
          )}
          {lines &&
            figures.series.map((s, i) =>
              s.values.map((v, n) => {
                // A value between two gaps has no line, so it always gets a dot.
                const alone = (s.values[n - 1] ?? null) === null && (s.values[n + 1] ?? null) === null;
                return (
                  v !== null &&
                  (alone || hover === n) && (
                    <span
                      key={`${s.key ?? s.label} ${n}`}
                      className={cn("pointer-events-none absolute size-2.5 -translate-x-1/2 -translate-y-1/2 rounded-full ring-2 ring-background", colorOf(s, i))}
                      style={{ left: `${center(n)}%`, top: `${top(v)}%` }}
                    />
                  )
                );
              }),
            )}
        </div>
        <div aria-hidden="true" className="relative mt-1 h-4 text-xs text-muted-foreground">
          {figures.categories.map(
            (c, i) =>
              i % labelEvery === 0 && (
                <span key={c.key} className={cn("absolute whitespace-nowrap", i > 0 && "-translate-x-1/2", i % (labelEvery * 2) !== 0 && "@max-md:hidden")} style={{ left: i === 0 ? 0 : `${center(i)}%` }}>
                  {categoryLabel(c, definition.interval, true)}
                </span>
              ),
          )}
        </div>
        {hover !== null && <Tooltip definition={definition} figures={figures} index={hover} className="top-0" style={hover < count / 2 ? { left: `${center(hover) + 4}%` } : { right: `${100 - center(hover) + 4}%` }} />}
      </div>
    </div>
  );
}

/** A report's figures in the form it asks for. Charts can be switched to a table with the same figures. */
export function ReportChart({ label, definition, figures }: ReportChartProps) {
  const [asTable, setAsTable] = useState(false);
  if (definition.form === "Number") return <p className="text-4xl font-semibold">{formatFigure(definition.measure, figures.total)}</p>;
  if (figures.categories.length === 0 || (figures.total ?? 0) === 0) return <p className="text-sm text-muted-foreground">Nothing to show for this period.</p>;
  const always = definition.form === "Table";
  return (
    <div className="grid gap-3">
      {!always && (
        <div className="flex flex-wrap items-start justify-between gap-2">
          <Legend figures={figures} lines={definition.form === "Lines" && !asTable} />
          <button type="button" className="text-sm text-primary underline-offset-4 hover:underline" onClick={() => setAsTable(!asTable)}>
            {asTable ? "Show chart" : "Show table"}
          </button>
        </div>
      )}
      {always || asTable ? (
        <FigureTable label={label} definition={definition} figures={figures} />
      ) : definition.interval ? (
        <OverTime label={label} definition={definition} figures={figures} />
      ) : (
        <FieldBars definition={definition} figures={figures} />
      )}
      {figures.leftOut > 0 && <p className="text-xs text-muted-foreground">{figures.leftOut} more with fewer tickets aren&apos;t shown.</p>}
    </div>
  );
}
