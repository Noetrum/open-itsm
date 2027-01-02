import { Link } from "@tanstack/react-router";
import { ChartColumn, LayoutDashboard } from "lucide-react";
import { useHomePage, useMe, useReportRoles, useSavedDashboards, useSavedReports, type ReportSharing } from "@/api/queries";
import { Badge } from "@/components/ui/badge";
import { buttonVariants } from "@/components/ui/button";
import { PageHeader } from "@/components/ui/PageHeader";
import { EmptyState, ErrorMessage, Loading } from "@/components/ui/states";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { HelpLink } from "@/help/HelpLink";
import { shipped, t } from "@/i18n/i18n";
import { describeReport, describeSharing } from "@/reports/savedReportModel";

interface Listed {
  id: string;
  description: string | null;
  sharing: ReportSharing;
  owner: { displayName: string };
  isMine: boolean;
}

function Sharing({ item, roleNames }: { item: Listed; roleNames: ReadonlyMap<string, string> }) {
  return <Badge tone={item.sharing.audience === "Private" ? "neutral" : "info"}>{describeSharing(item.sharing, roleNames)}</Badge>;
}

const linkClass = "font-medium text-primary underline-offset-4 hover:underline";

/** Reports and dashboards people put together: your own, and those shared with you. */
export function ReportsPage() {
  const reports = useSavedReports();
  const dashboards = useSavedDashboards();
  const homeId = useHomePage().data?.dashboardId;
  const canShare = useMe().data?.permissions.some((p) => p.permission === "reports.share") ?? false;
  const roles = useReportRoles({ enabled: canShare });
  const roleNames = new Map(roles.data?.map((r) => [r.key, shipped(r.name)]));

  return (
    <section className="grid gap-6">
      <PageHeader
        title={
          <>
            {t("Reports")} <HelpLink topic="savedReports" />
          </>
        }
        description={t("Figures you choose yourself. Everyone sees them over only the tickets they can see.")}
        actions={
          <>
            <Link to="/reports/transfer" className={buttonVariants({ variant: "outline" })}>
              {t("Export and import")}
            </Link>
            <Link to="/dashboards/new" className={buttonVariants({ variant: "outline" })}>
              {t("New dashboard")}
            </Link>
            <Link to="/reports/new" className={buttonVariants()}>
              {t("New report")}
            </Link>
          </>
        }
      />
      <section aria-labelledby="dashboards-title" className="grid gap-3">
        <h2 id="dashboards-title" className="text-lg font-semibold">
          {t("Dashboards")}
        </h2>
        {dashboards.isPending ? (
          <Loading />
        ) : dashboards.isError ? (
          <ErrorMessage onRetry={() => void dashboards.refetch()}>{dashboards.error.message}</ErrorMessage>
        ) : dashboards.data.length === 0 ? (
          <EmptyState icon={LayoutDashboard}>{t("No dashboards yet. Put saved reports together on one page.")}</EmptyState>
        ) : (
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>{t("Name")}</TableHead>
                <TableHead>{t("Reports")}</TableHead>
                <TableHead>{t("Made by")}</TableHead>
                <TableHead>{t("Shared with")}</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {dashboards.data.map((d) => (
                <TableRow key={d.id}>
                  <TableCell>
                    <Link to="/dashboards/$id" params={{ id: d.id }} className={linkClass}>
                      {d.name}
                    </Link>
                    {d.id === homeId && (
                      <Badge tone="neutral" className="ml-2">
                        {t("Home page")}
                      </Badge>
                    )}
                    {d.description && <span className="block text-xs text-muted-foreground">{d.description}</span>}
                  </TableCell>
                  <TableCell>{d.tiles.length}</TableCell>
                  <TableCell>{d.isMine ? t("You") : d.owner.displayName}</TableCell>
                  <TableCell>
                    <Sharing item={d} roleNames={roleNames} />
                  </TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        )}
      </section>
      <section aria-labelledby="reports-title" className="grid gap-3">
        <h2 id="reports-title" className="text-lg font-semibold">
          {t("Saved reports")}
        </h2>
        {reports.isPending ? (
          <Loading />
        ) : reports.isError ? (
          <ErrorMessage onRetry={() => void reports.refetch()}>{reports.error.message}</ErrorMessage>
        ) : reports.data.length === 0 ? (
          <EmptyState icon={ChartColumn}>{t("No saved reports yet.")}</EmptyState>
        ) : (
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>{t("Name")}</TableHead>
                <TableHead>{t("Shows")}</TableHead>
                <TableHead>{t("Made by")}</TableHead>
                <TableHead>{t("Shared with")}</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {reports.data.map((r) => (
                <TableRow key={r.id}>
                  <TableCell>
                    <Link to="/reports/$id" params={{ id: r.id }} className={linkClass}>
                      {r.name}
                    </Link>
                    {r.description && <span className="block text-xs text-muted-foreground">{r.description}</span>}
                  </TableCell>
                  <TableCell>{describeReport(r.definition)}</TableCell>
                  <TableCell>{r.isMine ? t("You") : r.owner.displayName}</TableCell>
                  <TableCell>
                    <Sharing item={r} roleNames={roleNames} />
                  </TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        )}
      </section>
    </section>
  );
}
