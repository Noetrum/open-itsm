import { refusal } from "@/i18n/refusals/refusals";
import { triggerName } from "./ruleModel";
import { Link } from "@tanstack/react-router";
import type { Schemas } from "@/api/client";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EmptyState } from "@/components/ui/states";
import { History } from "lucide-react";
import { locale, t } from "@/i18n/i18n";

type Run = Schemas["AutomationRunDto"];

const statusClass: Readonly<Record<string, string>> = {
  Succeeded: "text-foreground",
  Failed: "text-destructive",
  Skipped: "text-muted-foreground",
  Running: "text-muted-foreground",
};

const runStatuses: Readonly<Record<string, string>> = { Succeeded: t("Succeeded"), Failed: t("Failed"), Skipped: t("Skipped|run"), Running: t("Running") };

export function RunsTable({ runs, showRule = true }: { runs: readonly Run[]; showRule?: boolean }) {
  if (runs.length === 0) return <EmptyState icon={History}>{t("No runs yet.")}</EmptyState>;
  return (
    <Table>
      <TableHeader>
        <TableRow>
          <TableHead>{t("Started")}</TableHead>
          {showRule && <TableHead>{t("Rule")}</TableHead>}
          <TableHead>{t("Event")}</TableHead>
          <TableHead>{t("Work item")}</TableHead>
          <TableHead>{t("Step")}</TableHead>
          <TableHead>{t("Status")}</TableHead>
          <TableHead>{t("Detail")}</TableHead>
        </TableRow>
      </TableHeader>
      <TableBody>
        {runs.map((run) => (
          <TableRow key={run.id}>
            <TableCell className="whitespace-nowrap">{new Date(run.startedAt).toLocaleString(locale())}</TableCell>
            {showRule && <TableCell>{run.ruleKey}</TableCell>}
            <TableCell>{triggerName(run.eventType)}</TableCell>
            <TableCell>
              <Link to="/work-items/$id" params={{ id: run.workItemId }} className="text-primary underline-offset-4 hover:underline">
                {t("Open|verb")}<span className="sr-only"> {t("work item {id}", { id: run.workItemId })}</span>
              </Link>
            </TableCell>
            <TableCell>{run.depth}</TableCell>
            {/* Unknown statuses (the set may grow) render as plain text. */}
            <TableCell className={statusClass[run.status] ?? ""}>{runStatuses[run.status] ?? run.status}</TableCell>
            <TableCell className="text-xs">{run.detail && refusal(run.detail)}</TableCell>
          </TableRow>
        ))}
      </TableBody>
    </Table>
  );
}
