import { useNavigate } from "@tanstack/react-router";
import { useState } from "react";
import { ApiError } from "@/api/client";
import { fieldErrors } from "@/api/problems";
import { useDeleteSlaPolicy, useSaveSlaPolicy, useSlaCalendars, useSlaPolicy, useType, type SlaPolicy } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { PolicyForm } from "@/sla/PolicyForm";

function generalError(error: unknown): string | undefined {
  if (!(error instanceof ApiError)) return error instanceof Error ? error.message : undefined;
  if (error.status === 412) return "Someone else changed this policy. Reload it to see their changes, then save again.";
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

  if (calendars.isPending) return <p role="status" className="text-muted-foreground">Loading…</p>;
  if (calendars.isError) {
    return (
      <p role="alert" className="text-destructive">
        {calendars.error.message}
      </p>
    );
  }

  return (
    <section className="mx-auto grid max-w-4xl gap-4">
      <div className="flex items-center justify-between gap-4">
        <h1 className="text-xl font-semibold">{existing ? existing.policy.name : "New SLA policy"}</h1>
        {existing && (
          <Button
            variant="outline"
            disabled={remove.isPending}
            onClick={() => {
              if (!window.confirm(`Delete policy '${existing.policy.key}'? Items it already applies to keep their timers.`)) return;
              remove.mutate({ key: existing.policy.key, etag: existing.etag }, { onSuccess: () => void navigate({ to: "/sla" }) });
            }}
          >
            Delete
          </Button>
        )}
      </div>
      <p className="text-sm text-muted-foreground">Changes apply to items created from now on; items already running keep the targets they started with.</p>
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
  if (policy.isPending) return <p role="status" className="text-muted-foreground">Loading…</p>;
  if (policy.isError) {
    return (
      <p role="alert" className="text-destructive">
        {policy.error.message}
      </p>
    );
  }
  // Keyed by ETag so a reload after a conflict starts from the saved policy.
  return <Editor key={policy.data.etag ?? policyKey} existing={policy.data} />;
}
