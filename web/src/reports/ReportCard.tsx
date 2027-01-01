import { Link } from "@tanstack/react-router";
import { useReportFigures, type SavedReport } from "@/api/queries";
import { Card } from "@/components/ui/card";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { cn } from "@/lib/utils";
import { ReportChart } from "./ReportChart";
import { describeReport } from "./savedReportModel";

/** A saved report with its figures, as a tile of a dashboard. */
export function ReportCard({ report, className }: { report: SavedReport; className?: string }) {
  const figures = useReportFigures(report.id);
  return (
    <Card className={cn("grid min-w-0 content-start gap-3", className)}>
      <div>
        <h2 className="font-semibold">
          <Link to="/reports/$id" params={{ id: report.id }} className="underline-offset-4 hover:underline">
            {report.name}
          </Link>
        </h2>
        <p className="text-xs text-muted-foreground">{describeReport(report.definition)}</p>
      </div>
      {figures.isPending ? (
        <Loading />
      ) : figures.isError ? (
        <ErrorMessage onRetry={() => void figures.refetch()}>{figures.error.message}</ErrorMessage>
      ) : (
        <ReportChart label={report.name} definition={report.definition} figures={figures.data} />
      )}
    </Card>
  );
}
