import { triggerName } from "@/automation/ruleModel";
import { CardTitle } from "@/components/ui/card";
import { Link } from "@tanstack/react-router";
import { useAutomationRules, useAutomationRuns } from "@/api/queries";
import { RunsTable } from "@/automation/RunsTable";
import { Button, buttonVariants } from "@/components/ui/button";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { HelpLink } from "@/help/HelpLink";
import { useTypeName } from "@/workItems/useTypeNames";
import { PageTitle } from "@/components/ui/PageTitle";
import { EmptyState, ErrorMessage, Loading } from "@/components/ui/states";
import { Workflow } from "lucide-react";
import { t } from "@/i18n/i18n";

export function AutomationRulesPage() {
  const rules = useAutomationRules();
  const runs = useAutomationRuns({});
  const typeName = useTypeName();

  return (
    <section className="grid gap-6">
      <div className="flex items-end justify-between gap-4">
        <div>
          <PageTitle>{t("Automation")} <HelpLink topic="automation" /></PageTitle>
          <p className="text-sm text-muted-foreground">{t("Rules run after a work item is saved and act as the rule, not as the person who saved it.")}</p>
        </div>
        <Link to="/automation/new" className={buttonVariants()}>
          {t("New rule")}
        </Link>
      </div>

      {rules.isPending ? (
        <Loading />
      ) : rules.isError ? (
        <ErrorMessage onRetry={() => void rules.refetch()}>{rules.error.message}</ErrorMessage>
      ) : rules.data.length === 0 ? (
        <EmptyState icon={Workflow}>{t("No automation rules yet.")}</EmptyState>
      ) : (
        <Table>
          <TableHeader>
            <TableRow>
              <TableHead>{t("Order|sequence")}</TableHead>
              <TableHead>{t("Rule")}</TableHead>
              <TableHead>{t("Type")}</TableHead>
              <TableHead>{t("Triggers")}</TableHead>
              <TableHead>{t("Enabled")}</TableHead>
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
                <TableCell>{rule.schedule ? t("Every {minutes} min", { minutes: rule.schedule.everyMinutes }) : rule.triggers.map(triggerName).join(", ")}</TableCell>
                <TableCell>{rule.isEnabled ? t("Yes") : t("No")}</TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      )}

      <div className="grid gap-3">
        <CardTitle>{t("Recent runs")}</CardTitle>
        {runs.isError ? (
          <ErrorMessage onRetry={() => void runs.refetch()}>{runs.error.message}</ErrorMessage>
        ) : (
          <>
            <RunsTable runs={runs.data?.pages.flatMap((p) => p.items) ?? []} />
            {runs.hasNextPage && (
              <Button variant="outline" onClick={() => void runs.fetchNextPage()} disabled={runs.isFetchingNextPage}>
                {runs.isFetchingNextPage ? t("Loading…") : t("Load more")}
              </Button>
            )}
          </>
        )}
      </div>
    </section>
  );
}
