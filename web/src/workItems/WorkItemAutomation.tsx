import { Link } from "@tanstack/react-router";
import { useAutomationRuns } from "@/api/queries";
import { Badge, type BadgeTone } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card, CardTitle } from "@/components/ui/card";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { t } from "@/i18n/i18n";
import { formatDateTime } from "@/lib/dates";
import { refusal } from "@/i18n/refusals/refusals";

const statuses: Readonly<Record<string, { label: string; tone: BadgeTone }>> = {
  Succeeded: { label: t("Succeeded"), tone: "success" },
  Failed: { label: t("Failed"), tone: "danger" },
  Skipped: { label: t("Skipped|run"), tone: "neutral" },
  Running: { label: t("Running"), tone: "info" },
};

/** What automation rules did on this ticket, for people who manage them. */
export function WorkItemAutomation({ workItemId }: { workItemId: string }) {
  const runs = useAutomationRuns({ workItemId });
  const items = runs.data?.pages.flatMap((p) => p.items) ?? [];
  return (
    <Card className="grid gap-3">
      <CardTitle>{t("Automation runs")}</CardTitle>
      {runs.isPending ? (
        <Loading />
      ) : runs.isError ? (
        <ErrorMessage onRetry={() => void runs.refetch()}>{runs.error.message}</ErrorMessage>
      ) : items.length === 0 ? (
        <p className="text-sm text-muted-foreground">{t("No rule has run on this ticket.")}</p>
      ) : (
        <ul className="grid gap-3">
          {items.map((run) => (
            <li key={run.id} className="grid gap-0.5 text-sm">
              <div className="flex flex-wrap items-center justify-between gap-x-2">
                <Link to="/automation/$key" params={{ key: run.ruleKey }} className="min-w-0 break-all text-primary underline-offset-4 hover:underline">
                  {run.ruleKey}
                </Link>
                {/* More statuses may be added later; show them as they are. */}
                <Badge tone={statuses[run.status]?.tone ?? "neutral"}>{statuses[run.status]?.label ?? run.status}</Badge>
              </div>
              {run.detail && <p className="text-xs break-words">{refusal(run.detail)}</p>}
              <p className="text-xs text-muted-foreground">{formatDateTime(run.startedAt)}</p>
            </li>
          ))}
        </ul>
      )}
      {runs.hasNextPage && (
        <div>
          <Button size="sm" variant="outline" disabled={runs.isFetchingNextPage} onClick={() => void runs.fetchNextPage()}>
            {runs.isFetchingNextPage ? t("Loading…") : t("Load older")}
          </Button>
        </div>
      )}
    </Card>
  );
}
