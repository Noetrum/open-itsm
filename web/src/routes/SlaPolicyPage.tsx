import { useNavigate } from "@tanstack/react-router";
import { useState } from "react";
import { ApiError } from "@/api/client";
import { fieldErrors } from "@/api/problems";
import { useDeleteSlaPolicy, useSaveSlaPolicy, useSlaCalendars, useSlaPolicy, useType, type SlaPolicy } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { PolicyForm } from "@/sla/PolicyForm";
import { PageTitle } from "@/components/ui/PageTitle";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { confirmAction } from "@/components/ui/confirm";
import { t } from "@/i18n/i18n";

function generalError(error: unknown): string | undefined {
  if (!(error instanceof ApiError)) return error instanceof Error ? error.message : undefined;
  if (error.status === 412) return t("Someone else changed this policy. Reload it to see their changes, then save again.");
  return Object.keys(fieldErrors(error)).length === 0 ? error.message : undefined;
}

function Editor({ existing }: { existing?: { policy: SlaPolicy; etag: string | undefined } }) {
  const navigate = useNavigate();
  const [typeKey, setTypeKey] = useState(existing?.policy.typeKey ?? "incident");
  const type = useType(typeKey);
  const calendars = useSlaCalendars();
  const save = useSaveSlaPolicy();
  const remove = useDeleteSlaPolicy();
  const general = generalError(save.error) ?? generalError(remove.error);

  if (calendars.isPending) return <Loading />;
  if (calendars.isError) {
    return (
      <ErrorMessage onRetry={() => void calendars.refetch()}>{calendars.error.message}</ErrorMessage>
    );
  }

  return (
    <section className="mx-auto grid max-w-4xl gap-4">
      <div className="flex items-center justify-between gap-4">
        <PageTitle>{existing ? existing.policy.name : t("New SLA policy")}</PageTitle>
        {existing && (
          <Button
            variant="destructive-outline"
            disabled={remove.isPending}
            onClick={async () => {
              if (!(await confirmAction({ title: t("Delete policy '{key}'?", { key: existing.policy.key }), description: t("Items it already applies to keep their timers."), action: t("Delete policy") }))) return;
              remove.mutate({ key: existing.policy.key, etag: existing.etag }, { onSuccess: () => void navigate({ to: "/sla" }) });
            }}
          >
            {t("Delete")}
          </Button>
        )}
      </div>
      <p className="text-sm text-muted-foreground">{t("Changes apply to items created from now on; items already running keep the targets they started with.")}</p>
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
        <PolicyForm
          initial={existing?.policy}
          calendars={calendars.data}
          type={type.data}
          onTypeKeyChange={setTypeKey}
          submitting={save.isPending}
          serverErrors={fieldErrors(save.error)}
          onSubmit={(request) =>
            save.mutate(
              { request, existing: existing && { etag: existing.etag } },
              { onSuccess: (policy) => void navigate({ to: "/sla/policies/$key", params: { key: policy.key } }) },
            )
          }
        />
      </Card>
    </section>
  );
}

export function NewSlaPolicyPage() {
  return <Editor />;
}

export function SlaPolicyPage({ policyKey }: { policyKey: string }) {
  const policy = useSlaPolicy(policyKey);
  if (policy.isPending) return <Loading />;
  if (policy.isError) {
    return (
      <ErrorMessage onRetry={() => void policy.refetch()}>{policy.error.message}</ErrorMessage>
    );
  }
  // Keyed by ETag so a reload after a conflict starts from the saved policy.
  return <Editor key={policy.data.etag ?? policyKey} existing={policy.data} />;
}
