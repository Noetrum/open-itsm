import { useNavigate } from "@tanstack/react-router";
import { useState } from "react";
import { ApiError } from "@/api/client";
import { fieldErrors } from "@/api/problems";
import {
  useAutomationRule,
  useAutomationRuns,
  useAutomationWebhookTargets,
  useDeleteAutomationRule,
  useSaveAutomationRule,
  useTestAutomationRule,
  useType,
  type AutomationRule,
} from "@/api/queries";
import { RuleForm } from "@/automation/RuleForm";
import { RuleTester } from "@/automation/RuleTester";
import { RunsTable } from "@/automation/RunsTable";
import { Button } from "@/components/ui/button";
import { Card, CardTitle } from "@/components/ui/card";
import { PageTitle } from "@/components/ui/PageTitle";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { confirmAction } from "@/components/ui/confirm";
import { t } from "@/i18n/i18n";

function conflictMessage(error: unknown): string | undefined {
  if (!(error instanceof ApiError)) return error instanceof Error ? error.message : undefined;
  if (error.status === 412) return t("Someone else changed this rule. Reload it to see their changes, then save again.");
  return Object.keys(fieldErrors(error)).length === 0 ? error.message : undefined;
}

function Editor({ existing }: { existing?: { rule: AutomationRule; etag: string | undefined } }) {
  const navigate = useNavigate();
  const [typeKey, setTypeKey] = useState(existing?.rule.typeKey ?? "incident");
  const type = useType(typeKey);
  const webhookTargets = useAutomationWebhookTargets();
  const save = useSaveAutomationRule();
  const remove = useDeleteAutomationRule();
  const test = useTestAutomationRule();
  const runs = useAutomationRuns({ ruleKey: existing?.rule.key });

  const general = conflictMessage(save.error) ?? conflictMessage(remove.error);

  return (
    <section className="mx-auto grid max-w-4xl gap-4">
      <div className="flex items-center justify-between gap-4">
        <PageTitle>{existing ? existing.rule.name : t("New automation rule")}</PageTitle>
        {existing && (
          <Button
            variant="destructive-outline"
            disabled={remove.isPending}
            onClick={async () => {
              if (!(await confirmAction({ title: t("Delete rule '{key}'?", { key: existing.rule.key }), description: t("Its run log is kept."), action: t("Delete rule") }))) return;
              remove.mutate({ key: existing.rule.key, etag: existing.etag }, { onSuccess: () => void navigate({ to: "/automation" }) });
            }}
          >
            {t("Delete")}
          </Button>
        )}
      </div>
      {general && (
        <p role="alert" className="text-sm text-destructive">
          {general}
        </p>
      )}
      {type.isError && (
        <p role="alert" className="text-sm text-destructive">
          {t("Type '{typeKey}': {message}", { typeKey, message: type.error.message })}
        </p>
      )}
      <Card>
        <RuleForm
          initial={existing?.rule}
          type={type.data}
          webhookTargets={webhookTargets.data}
          onTypeKeyChange={setTypeKey}
          submitting={save.isPending}
          serverErrors={fieldErrors(save.error)}
          onSubmit={(request) =>
            save.mutate(
              { request, existing: existing && { etag: existing.etag } },
              { onSuccess: (rule) => void navigate({ to: "/automation/$key", params: { key: rule.key } }) },
            )
          }
          renderTester={(draft) => (
            <RuleTester
              draft={draft}
              initialStatus={type.data?.lifecycle?.initialStatus}
              testing={test.isPending}
              result={test.data}
              error={test.error ? (Object.values(fieldErrors(test.error))[0] ?? test.error.message) : undefined}
              onTest={(request) => test.mutate(request)}
            />
          )}
        />
      </Card>
      {existing && (
        <div className="grid gap-3">
          <CardTitle>{t("Runs")}</CardTitle>
          <RunsTable runs={runs.data?.pages.flatMap((p) => p.items) ?? []} showRule={false} />
          {runs.hasNextPage && (
            <Button variant="outline" onClick={() => void runs.fetchNextPage()} disabled={runs.isFetchingNextPage}>
              {t("Load more")}
            </Button>
          )}
        </div>
      )}
    </section>
  );
}

export function NewAutomationRulePage() {
  return <Editor />;
}

export function AutomationRulePage({ ruleKey }: { ruleKey: string }) {
  const rule = useAutomationRule(ruleKey);
  if (rule.isPending) return <Loading />;
  if (rule.isError) {
    return (
      <ErrorMessage onRetry={() => void rule.refetch()}>{rule.error.message}</ErrorMessage>
    );
  }
  // Keyed by ETag so a reload after a conflict starts from the saved rule.
  return <Editor key={rule.data.etag ?? ruleKey} existing={rule.data} />;
}
