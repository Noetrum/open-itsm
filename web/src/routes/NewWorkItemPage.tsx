import { Link, useNavigate } from "@tanstack/react-router";
import { useRef, useState } from "react";
import { fieldErrors } from "@/api/problems";
import { useCreateWorkItem, useMe, useType } from "@/api/queries";
import { Card } from "@/components/ui/card";
import { toCreateRequest, type FormRecord } from "@/forms/formRules";
import { useUnsavedWarning } from "@/forms/useUnsavedWarning";
import { MetadataForm } from "@/forms/MetadataForm";
import { createFormFields, withPortalChannel, type ItilValues } from "@/workItems/itilModel";
import { PageHeader } from "@/components/ui/PageHeader";
import { lastListSearch } from "@/workItems/listSearch";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { shipped, t } from "@/i18n/i18n";

/** Creates a work item, then opens it: there may be more to do there, such as asking for a change's approval. */
export function NewWorkItemPage({ typeKey, portal = false }: { typeKey: string; portal?: boolean }) {
  const type = useType(typeKey);
  const me = useMe();
  const create = useCreateWorkItem();
  const navigate = useNavigate();
  const [dirty, setDirty] = useState(false);
  useUnsavedWarning(dirty);
  // One key per logical submission: retrying the same content reuses it, so it can't create twice.
  const pending = useRef<{ body: string; key: string } | null>(null);

  const submit = (record: FormRecord, itil: ItilValues) => {
    const request = toCreateRequest(record, portal ? withPortalChannel(type.data?.coreFields ?? [], itil) : itil);
    const body = JSON.stringify(request);
    if (pending.current?.body !== body) pending.current = { body, key: crypto.randomUUID() };
    create.mutate(
      { request, idempotencyKey: pending.current.key },
      {
        onSuccess: (created) => {
          pending.current = null;
          void (portal ? navigate({ to: "/portal/requests/$id", params: { id: created.id }, ignoreBlocker: true }) : navigate({ to: "/work-items/$id", params: { id: created.id }, ignoreBlocker: true }));
        },
      },
    );
  };

  if (type.isPending) return <Loading />;
  if (type.isError) {
    return (
      <ErrorMessage onRetry={() => void type.refetch()}>{type.error.message}</ErrorMessage>
    );
  }

  const errors = fieldErrors(create.error);
  const generalError = create.error && Object.keys(errors).length === 0 ? create.error.message : undefined;

  return (
    <section className="mx-auto grid max-w-2xl gap-4">
      <PageHeader
        back={
          portal ? (
            <Link to="/portal" className="text-sm text-muted-foreground underline-offset-4 hover:underline">
              {t("← Portal")}
            </Link>
          ) : (
            <Link to="/work-items" search={lastListSearch()} className="text-sm text-muted-foreground underline-offset-4 hover:underline">
              {t("← Work items")}
            </Link>
          )
        }
        title={t("New {type}", { type: shipped(type.data.name) })}
      />
      {/* Not onInput: it comes before a select's change event, and rendering in between puts the old choice back. */}
      <Card onChange={() => setDirty(true)}>
        {generalError && (
          <p role="alert" className="mb-4 text-sm text-destructive">
            {generalError}
          </p>
        )}
        <MetadataForm
          typeKey={type.data.key}
          fields={type.data.fields}
          rules={type.data.rules}
          coreFields={createFormFields(type.data.coreFields, { portal, canReadPeople: me.data?.permissions.some((p) => p.permission === "people.read") ?? false })}
          allCoreFields={type.data.coreFields}
          submitting={create.isPending}
          serverErrors={errors}
          priorityHint={portal ? t("Leave this at Normal unless it stops you or others from working.") : undefined}
          onSubmit={submit}
        />
      </Card>
    </section>
  );
}
