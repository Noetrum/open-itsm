import { useNavigate } from "@tanstack/react-router";
import { useRef } from "react";
import { fieldErrors } from "@/api/problems";
import { useCreateWorkItem, useMe, useType } from "@/api/queries";
import { Card } from "@/components/ui/card";
import { toCreateRequest, type FormRecord } from "@/forms/formRules";
import { MetadataForm } from "@/forms/MetadataForm";
import { createFormFields, withPortalChannel, type ItilValues } from "@/workItems/itilModel";

/** Creates a work item, then opens it: there may be more to do there, such as asking for a change's approval. */
export function NewWorkItemPage({ typeKey, portal = false }: { typeKey: string; portal?: boolean }) {
  const type = useType(typeKey);
  const me = useMe();
  const create = useCreateWorkItem();
  const navigate = useNavigate();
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
          void (portal ? navigate({ to: "/portal/requests/$id", params: { id: created.id } }) : navigate({ to: "/work-items/$id", params: { id: created.id } }));
        },
      },
    );
  };

  if (type.isPending) return <p role="status" className="text-muted-foreground">Loading…</p>;
  if (type.isError) {
    return (
      <p role="alert" className="text-destructive">
        {type.error.message}
      </p>
    );
  }

  const errors = fieldErrors(create.error);
  const generalError = create.error && Object.keys(errors).length === 0 ? create.error.message : undefined;

  return (
    <section className="mx-auto grid max-w-2xl gap-4">
      <h1 className="text-xl font-semibold">New {type.data.name}</h1>
      <Card>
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
          onSubmit={submit}
        />
      </Card>
    </section>
  );
}
