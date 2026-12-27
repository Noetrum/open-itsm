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
import { Card } from "@/components/ui/card";

function conflictMessage(error: unknown): string | undefined {
  if (!(error instanceof ApiError)) return error instanceof Error ? error.message : undefined;
  if (error.status === 412) return "Someone else changed this rule. Reload it to see their changes, then save again.";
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
  const runs = useAutomationRuns(existing?.rule.key);

  const general = conflictMessage(save.error) ?? conflictMessage(remove.error);

  return (
    <section className="mx-auto grid max-w-4xl gap-4">
      <div className="flex items-center justify-between gap-4">
        <h1 className="text-xl font-semibold">{existing ? existing.rule.name : "New automation rule"}</h1>
        {existing && (
          <Button
            variant="outline"
            disabled={remove.isPending}
            onClick={() => {
              if (!window.confirm(`Delete rule '${existing.rule.key}'? Its run log is kept.`)) return;
              remove.mutate({ key: existing.rule.key, etag: existing.etag }, { onSuccess: () => void navigate({ to: "/automation" }) });
            }}
          >
            Delete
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
          Type &apos;{typeKey}&apos;: {type.error.message}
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
          <h2 className="font-semibold">Runs</h2>
          <RunsTable runs={runs.data?.pages.flatMap((p) => p.items) ?? []} showRule={false} />
          {runs.hasNextPage && (
            <Button variant="outline" onClick={() => void runs.fetchNextPage()} disabled={runs.isFetchingNextPage}>
              Load more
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
  if (rule.isPending) return <p role="status" className="text-muted-foreground">Loading…</p>;
  if (rule.isError) {
    return (
      <p role="alert" className="text-destructive">
        {rule.error.message}
      </p>
    );
  }
  // Keyed by ETag so a reload after a conflict starts from the saved rule.
  return <Editor key={rule.data.etag ?? ruleKey} existing={rule.data} />;
}
