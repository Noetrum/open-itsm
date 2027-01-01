import { Link, useNavigate } from "@tanstack/react-router";
import { useRef, useState } from "react";
import { useCatalogOffer, useSubmitCatalogRequest, type SubmitCatalogRequest } from "@/api/catalog";
import { ApiError } from "@/api/client";
import { fieldErrors } from "@/api/problems";
import { useMe } from "@/api/queries";
import { iconFor } from "@/catalog/catalogModel";
import { CatalogRequestForm } from "@/catalog/CatalogRequestForm";
import { useUnsavedWarning } from "@/forms/useUnsavedWarning";
import { Card } from "@/components/ui/card";
import { PageTitle } from "@/components/ui/PageTitle";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { t } from "@/i18n/i18n";

/** Requests one catalog item, then opens the new request. */
export function CatalogRequestPage({ itemKey }: { itemKey: string }) {
  const offer = useCatalogOffer(itemKey);
  const me = useMe();
  const submit = useSubmitCatalogRequest(itemKey);
  const navigate = useNavigate();
  const [dirty, setDirty] = useState(false);
  useUnsavedWarning(dirty);
  // One key per logical submission: retrying the same content reuses it, so it can't create twice.
  const pending = useRef<{ body: string; key: string } | null>(null);

  const send = (request: SubmitCatalogRequest) => {
    const body = JSON.stringify(request);
    if (pending.current?.body !== body) pending.current = { body, key: crypto.randomUUID() };
    submit.mutate(
      { request, idempotencyKey: pending.current.key },
      {
        onSuccess: (created) => {
          pending.current = null;
          void navigate({ to: "/portal/requests/$id", params: { id: created.id }, ignoreBlocker: true });
        },
        onError: (error) => {
          // A refusal is replayed for its key, but what caused it can be fixed elsewhere (such as a missing manager), so
          // the next try needs a new one. Without an answer the request may have worked: keep the key.
          if (error instanceof ApiError && error.status < 500) pending.current = null;
        },
      },
    );
  };

  if (offer.isPending || me.isPending) return <Loading />;
  if (offer.isError) {
    return (
      <ErrorMessage onRetry={() => void offer.refetch()}>{offer.error.message}</ErrorMessage>
    );
  }

  const errors = fieldErrors(submit.error);
  const general = submit.error && Object.keys(errors).length === 0 ? submit.error.message : undefined;

  return (
    <section className="mx-auto grid max-w-2xl gap-4">
      <div>
        <Link to="/portal" className="text-sm text-muted-foreground underline-offset-4 hover:underline">
          {t("← Portal")}
        </Link>
        <PageTitle className="mt-1">
          <span aria-hidden="true">{iconFor(offer.data.icon)}</span>
          {offer.data.name}
        </PageTitle>
        {(offer.data.description ?? offer.data.summary) && (
          <p className="whitespace-pre-wrap text-sm text-muted-foreground">{offer.data.description ?? offer.data.summary}</p>
        )}
        {offer.data.needsApproval && <p className="mt-1 text-sm">{t("This needs approval before work starts. You can follow it on your request.")}</p>}
      </div>
      <Card onChange={() => setDirty(true)}>
        {general && (
          <p role="alert" className="mb-4 text-sm text-destructive">
            {general}
          </p>
        )}
        <CatalogRequestForm
          offer={offer.data}
          canReadPeople={me.data?.permissions.some((p) => p.permission === "people.read") ?? false}
          submitting={submit.isPending}
          serverErrors={errors}
          onSubmit={send}
        />
      </Card>
    </section>
  );
}
