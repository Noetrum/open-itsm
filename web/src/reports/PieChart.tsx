import { useState } from "react";
import { locale, t } from "@/i18n/i18n";
import { cn } from "@/lib/utils";
import { CategoryName, type ReportChartProps } from "./ChartParts";
import { formatFigure, slicesOf } from "./savedReportModel";

const percent = new Intl.NumberFormat(locale(), { style: "percent", maximumFractionDigits: 0 });
/** The space between slices, as a percentage of the way round. */
const gap = 0.6;

/** Each value's share of the whole, as a ring with the total in the middle. Beside it are the names and figures, so nothing depends on color. */
export function PieChart({ label, definition, figures }: ReportChartProps) {
  const [hover, setHover] = useState<number | null>(null);
  const slices = slicesOf(figures, definition.groupBy);
  const on = hover === null ? undefined : slices[hover];
  const space = slices.length > 1 ? gap : 0;
  return (
    <div className="flex flex-wrap items-center gap-4">
      <div className="relative size-40 shrink-0">
        <svg viewBox="0 0 100 100" role="img" aria-label={label} className="size-full -rotate-90">
          {slices.map((s, i) => (
            <circle
              key={s.category.isOther ? "other" : (s.category.key ?? "none")}
              cx={50}
              cy={50}
              r={40}
              fill="none"
              pathLength={100}
              strokeWidth={16}
              strokeDasharray={`${Math.max(0.3, s.share * 100 - space)} 100`}
              strokeDashoffset={-s.start * 100}
              className={cn(s.color.stroke, "transition-opacity", hover !== null && hover !== i && "opacity-40")}
              style={{ pointerEvents: "stroke" }}
              onMouseEnter={() => setHover(i)}
              onMouseLeave={() => setHover(null)}
            />
          ))}
        </svg>
        <div aria-hidden="true" className="pointer-events-none absolute inset-0 grid place-content-center px-9 text-center">
          <span className={cn("font-semibold tabular-nums", definition.measure === "TimeSpent" ? "text-sm" : "text-xl")}>{formatFigure(definition.measure, on ? on.value : figures.total)}</span>
          <span className="line-clamp-2 text-xs break-words text-muted-foreground">{on ? on.category.label : t("Total")}</span>
        </div>
      </div>
      <ul className="grid min-w-48 flex-1 gap-1 text-sm" aria-label={t("Legend")}>
        {slices.map((s, i) => (
          <li
            key={s.category.isOther ? "other" : (s.category.key ?? "none")}
            className={cn("grid grid-cols-[auto_minmax(0,1fr)_auto_2.5rem] items-center gap-2 rounded px-1", hover === i && "bg-foreground/5")}
            onMouseEnter={() => setHover(i)}
            onMouseLeave={() => setHover(null)}
          >
            <span aria-hidden="true" className={cn("size-2.5 rounded-sm", s.color.bg)} />
            <CategoryName category={s.category} className="truncate" />
            <span className="text-right tabular-nums">{formatFigure(definition.measure, s.value)}</span>
            <span className="text-right text-muted-foreground tabular-nums">{percent.format(s.share)}</span>
          </li>
        ))}
      </ul>
    </div>
  );
}
