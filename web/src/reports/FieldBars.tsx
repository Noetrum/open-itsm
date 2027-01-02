import { useState } from "react";
import { cn } from "@/lib/utils";
import { t } from "@/i18n/i18n";
import { CategoryName, Tooltip, type ReportChartProps } from "./ChartParts";
import { categoryColors, formatFigure, partsOf, totalAt } from "./savedReportModel";

/** One row per value of a field, each a thin bar from a shared zero with its figure at the end. */
export function FieldBars({ definition, figures }: Omit<ReportChartProps, "label">) {
  const [hover, setHover] = useState<number | null>(null);
  const totals = figures.categories.map((_, i) => totalAt(figures, i));
  const max = definition.measure === "Rating" ? 5 : Math.max(1, ...totals);
  // A split's colors are those of its series.
  const colors = definition.splitBy ? [] : categoryColors(figures, definition.groupBy);
  return (
    <ul className="grid gap-2">
      {figures.categories.map((c, i) => (
        <li key={c.isOther ? "other" : (c.key ?? "none")} className="relative grid grid-cols-[minmax(0,9rem)_1fr_auto] items-center gap-3 text-sm" onMouseEnter={() => setHover(i)} onMouseLeave={() => setHover(null)}>
          <CategoryName category={c} className="truncate" />
          <span aria-hidden="true" className="flex h-3 gap-0.5">
            {partsOf(figures, i, max, colors[i]).map((part) => (
              <span key={part.key} className={cn("h-full last:rounded-r", part.color)} style={{ width: part.size }} />
            ))}
          </span>
          <span className="min-w-12 text-right tabular-nums">{formatFigure(definition.measure, definition.measure === "Tickets" ? totals[i] : figures.series[0]?.values[i])}</span>
          {hover === i && figures.series.length > 1 && <Tooltip definition={definition} figures={figures} index={i} className="top-6 left-40" />}
        </li>
      ))}
    </ul>
  );
}

/** One upright bar per value of a field, with its figure on top. Many of them scroll sideways, so their names stay readable. */
export function FieldColumns({ definition, figures }: Omit<ReportChartProps, "label">) {
  const [hover, setHover] = useState<number | null>(null);
  const totals = figures.categories.map((_, i) => totalAt(figures, i));
  const max = definition.measure === "Rating" ? 5 : Math.max(1, ...totals);
  const colors = definition.splitBy ? [] : categoryColors(figures, definition.groupBy);
  const count = figures.categories.length;
  return (
    <div className="relative">
      <div className="overflow-x-auto pb-1 contain-inline-size [scrollbar-width:thin]" tabIndex={0} role="group" aria-label={t("Vertical bars")}>
        <ul className="flex min-w-max">
          {figures.categories.map((c, i) => (
            <li key={c.isOther ? "other" : (c.key ?? "none")} className="flex w-20 min-w-0 flex-auto flex-col text-center text-sm" onMouseEnter={() => setHover(i)} onMouseLeave={() => setHover(null)}>
              <span className={cn("flex h-48 flex-col items-center justify-end border-b border-muted-foreground", hover === i && "bg-foreground/5")}>
                <span className="pb-1 text-xs tabular-nums">{formatFigure(definition.measure, definition.measure === "Tickets" ? totals[i] : figures.series[0]?.values[i])}</span>
                <span aria-hidden="true" className="flex w-6 flex-col-reverse gap-0.5" style={{ height: `${((totals[i] ?? 0) / max) * 85}%` }}>
                  {partsOf(figures, i, Math.max(totals[i] ?? 0, Number.MIN_VALUE), colors[i]).map((part) => (
                    <span key={part.key} className={cn("w-full shrink-0 last:rounded-t", part.color)} style={{ height: part.size }} />
                  ))}
                </span>
              </span>
              <CategoryName category={c} className="mx-1 mt-1 line-clamp-2 text-xs break-words" />
            </li>
          ))}
        </ul>
      </div>
      {hover !== null && figures.series.length > 1 && <Tooltip definition={definition} figures={figures} index={hover} className={cn("top-0", hover < count / 2 ? "right-0" : "left-0")} />}
    </div>
  );
}
