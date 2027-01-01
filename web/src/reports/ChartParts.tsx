import { Link } from "@tanstack/react-router";
import { useMe, type ReportDefinition, type ReportFigures } from "@/api/queries";
import { cn } from "@/lib/utils";
import { listMatchesReport } from "./reportModel";
import { categoryLabel, colorOf, formatFigure, type Category } from "./savedReportModel";

export interface ReportChartProps {
  /** Names the chart for people who can't see it. */
  label: string;
  definition: ReportDefinition;
  figures: ReportFigures;
}

/** A category's name, leading to its tickets. Where the list could show other tickets than those counted, it's only text. */
export function CategoryName({ category, className }: { category: Category; className?: string }) {
  const linked = listMatchesReport(useMe().data);
  return linked && category.filter ? (
    <Link to="/work-items" search={{ filter: category.filter }} title={category.label} className={cn("text-primary underline-offset-4 hover:underline", className)}>
      {category.label}
    </Link>
  ) : (
    <span className={className} title={category.label}>
      {category.label}
    </span>
  );
}

/** What the pointer is on, in words. */
export function Tooltip({ definition, figures, index, className, style }: Omit<ReportChartProps, "label"> & { index: number; className?: string; style?: React.CSSProperties }) {
  const category = figures.categories[index];
  if (!category) return null;
  const split = figures.series.length > 1;
  return (
    <div className={cn("pointer-events-none absolute z-10 min-w-36 rounded-md border bg-background px-3 py-2 text-sm shadow-md", className)} style={style} role="status">
      <p className="font-medium">{categoryLabel(category, definition.interval)}</p>
      {figures.series.map((s, i) => (
        <p key={s.key ?? s.label} className="flex items-center gap-1.5 tabular-nums">
          {split && <span aria-hidden="true" className={cn("size-2 rounded-sm", colorOf(s, i).bg)} />}
          <span className="font-medium">{formatFigure(definition.measure, s.values[index])}</span>
          {split && <span className="text-muted-foreground">{s.label}</span>}
        </p>
      ))}
    </div>
  );
}
