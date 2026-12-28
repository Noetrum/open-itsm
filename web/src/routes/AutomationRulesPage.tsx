import { Link } from "@tanstack/react-router";
import { useAutomationRules, useAutomationRuns } from "@/api/queries";
import { RunsTable } from "@/automation/RunsTable";
import { Button } from "@/components/ui/button";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { HelpLink } from "@/help/HelpLink";
import { useTypeName } from "@/workItems/useTypeNames";

export function AutomationRulesPage() {
  const rules = useAutomationRules();
  const runs = useAutomationRuns(undefined);
  const typeName = useTypeName();

  return (
    <section className="grid gap-6">
      <div className="flex items-end justify-between gap-4">
        <div>
          <h1 className="text-xl font-semibold">Automation <HelpLink topic="automation" /></h1>
          <p className="text-sm text-muted-foreground">Rules run after a work item is saved and act as the rule, not as the person who saved it.</p>
        </div>
        <Link to="/automation/new" className="inline-flex h-9 items-center rounded-md bg-primary px-4 text-sm font-medium text-primary-foreground">
          New rule
        </Link>
      </div>

      {rules.isPending ? (
        <p role="status" className="text-muted-foreground">Loading…</p>
      ) : rules.isError ? (
        <p role="alert" className="text-destructive">
          {rules.error.message}
        </p>
      ) : rules.data.length === 0 ? (
        <p className="text-sm text-muted-foreground">No automation rules yet.</p>
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>Order</TableHead>
              <TableHead>Rule</TableHead>
              <TableHead>Type</TableHead>
              <TableHead>Triggers</TableHead>
              <TableHead>Enabled</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {rules.data.map((rule) => (
              <TableRow key={rule.key}>
                <TableCell>{rule.order}</TableCell>
                <TableCell>
                  <Link to="/automation/$key" params={{ key: rule.key }} className="font-medium underline-offset-4 hover:underline">
                    {rule.name}
                  </Link>
                  <div className="font-mono text-xs text-muted-foreground">{rule.key}</div>
                </TableCell>
                <TableCell>{typeName(rule.typeKey)}</TableCell>
                <TableCell>{rule.schedule ? `Every ${rule.schedule.everyMinutes} min` : rule.triggers.join(", ")}</TableCell>
                <TableCell>{rule.isEnabled ? "Yes" : "No"}</TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      )}

      <div className="grid gap-3">
        <h2 className="font-semibold">Recent runs</h2>
        {runs.isError ? (
          <p role="alert" className="text-destructive">
            {runs.error.message}
          </p>
        ) : (
          <>
            <RunsTable runs={runs.data?.pages.flatMap((p) => p.items) ?? []} />
            {runs.hasNextPage && (
              <Button variant="outline" onClick={() => void runs.fetchNextPage()} disabled={runs.isFetchingNextPage}>
                {runs.isFetchingNextPage ? "Loading…" : "Load more"}
              </Button>
            )}
          </>
        )}
      </div>
    </section>
  );
}
