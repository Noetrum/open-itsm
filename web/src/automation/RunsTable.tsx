import { Link } from "@tanstack/react-router";
import type { Schemas } from "@/api/client";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { EmptyState } from "@/components/ui/states";
import { History } from "lucide-react";
import { locale } from "@/i18n/i18n";

type Run = Schemas["AutomationRunDto"];

const statusClass: Readonly<Record<string, string>> = {
  Succeeded: "text-foreground",
  Failed: "text-destructive",
  Skipped: "text-muted-foreground",
  Running: "text-muted-foreground",
};

export function RunsTable({ runs, showRule = true }: { runs: readonly Run[]; showRule?: boolean }) {
  if (runs.length === 0) return <EmptyState icon={History}>No runs yet.</EmptyState>;
  return (
    <Table>
      <TableHeader>
        <TableRow>
          <TableHead>Started</TableHead>
          {showRule && <TableHead>Rule</TableHead>}
          <TableHead>Event</TableHead>
          <TableHead>Work item</TableHead>
          <TableHead>Step</TableHead>
          <TableHead>Status</TableHead>
          <TableHead>Detail</TableHead>
        </TableRow>
      </TableHeader>
      <TableBody>
        {runs.map((run) => (
          <TableRow key={run.id}>
            <TableCell className="whitespace-nowrap">{new Date(run.startedAt).toLocaleString(locale())}</TableCell>
            {showRule && <TableCell>{run.ruleKey}</TableCell>}
            <TableCell>{run.eventType}</TableCell>
            <TableCell>
              <Link to="/work-items/$id" params={{ id: run.workItemId }} className="text-primary underline-offset-4 hover:underline">
                Open<span className="sr-only"> work item {run.workItemId}</span>
              </Link>
            </TableCell>
            <TableCell>{run.depth}</TableCell>
            {/* Unknown statuses (the set may grow) render as plain text. */}
            <TableCell className={statusClass[run.status] ?? ""}>{run.status}</TableCell>
            <TableCell className="text-xs">{run.detail}</TableCell>
          </TableRow>
        ))}
      </TableBody>
    </Table>
  );
}
