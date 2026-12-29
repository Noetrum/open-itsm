import { Link, useNavigate } from "@tanstack/react-router";
import { useState } from "react";
import { useCan } from "@/access/useCan";
import type { ResolvedType } from "@/api/client";
import { useValueLists } from "@/api/catalog";
import { useAddField, useCreateType, useField, useTypeDefinition, useUpdateField, useUpdateType } from "@/api/configuration";
import { fieldErrors } from "@/api/problems";
import { useType, useTypes } from "@/api/queries";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { FieldForm } from "@/configuration/FieldForm";
import { FieldsTable } from "@/configuration/FieldsTable";
import { LifecycleSection } from "@/configuration/LifecycleSection";
import { RulesSection } from "@/configuration/RulesSection";
import { saveError } from "@/configuration/saveError";
import { EditTypeForm, TypeForm } from "@/configuration/TypeForm";
import { useTypeName } from "@/workItems/useTypeNames";

const link = "underline underline-offset-4";

export function NewTypePage({ parentKey }: { parentKey?: string }) {
  const navigate = useNavigate();
  const types = useTypes();
  const create = useCreateType();
  const general = saveError(create.error, "type");
  return (
    <section className="mx-auto grid max-w-3xl gap-4">
      <h1 className="text-xl font-semibold">New type</h1>
      {general && (
        <p role="alert" className="text-sm text-destructive">
          {general}
        </p>
      )}
      {types.isPending ? (
        <p role="status" className="text-muted-foreground">Loading…</p>
      ) : types.isError ? (
        <p role="alert" className="text-destructive">
          {types.error.message}
        </p>
      ) : (
        <Card>
          <TypeForm
            types={types.data}
            parentKey={parentKey}
            submitting={create.isPending}
            serverErrors={fieldErrors(create.error)}
            onSubmit={(request) => create.mutate(request, { onSuccess: (type) => void navigate({ to: "/types/$key", params: { key: type.key } }) })}
          />
        </Card>
      )}
    </section>
  );
}

/** Advice about the type's configuration, such as a required field that a rule can hide. */
function Warnings({ warnings }: { warnings: ResolvedType["warnings"] }) {
  if (warnings.length === 0) return null;
  return (
    <div className="grid gap-1 rounded-md border border-amber-300 bg-amber-50 p-3 text-sm text-amber-900 dark:border-amber-700 dark:bg-amber-950 dark:text-amber-100">
      <h2 className="font-medium">Worth checking</h2>
      <ul className="list-disc pl-5">
        {warnings.map((w, i) => (
          <li key={i}>{w.message}</li>
        ))}
      </ul>
    </div>
  );
}

function Failure({ message }: { message: string | undefined }) {
  if (!message) return null;
  return (
    <p role="alert" className="text-sm text-destructive">
      {message}
    </p>
  );
}

function AddField({ type, onClose }: { type: ResolvedType; onClose: () => void }) {
  const types = useTypes();
  const lists = useValueLists();
  const add = useAddField(type.key);
  return (
    <Card className="grid gap-4">
      <Failure message={saveError(add.error, "type")} />
      <FieldForm
        type={type}
        types={types.data ?? []}
        lists={lists.data ?? []}
        submitting={add.isPending}
        serverErrors={fieldErrors(add.error)}
        onSubmit={(request) => add.mutate(request, { onSuccess: onClose })}
        onCancel={onClose}
      />
    </Card>
  );
}

function EditField({ type, fieldKey, onClose }: { type: ResolvedType; fieldKey: string; onClose: () => void }) {
  const types = useTypes();
  const lists = useValueLists();
  const field = useField(type.key, fieldKey);
  const update = useUpdateField(type.key);
  if (field.isPending) return <p role="status" className="text-muted-foreground">Loading…</p>;
  if (field.isError) return <Failure message={field.error.message} />;
  return (
    <Card className="grid gap-4">
      <Failure message={saveError(update.error, "field")} />
      <FieldForm
        // Reloaded after someone else's change, it starts from what they saved.
        key={field.data.etag}
        type={type}
        existing={field.data.field}
        types={types.data ?? []}
        lists={lists.data ?? []}
        submitting={update.isPending}
        serverErrors={fieldErrors(update.error)}
        onSubmit={(request) => update.mutate({ field: request, etag: field.data.etag }, { onSuccess: onClose })}
        onCancel={onClose}
      />
    </Card>
  );
}

function Fields({ type }: { type: ResolvedType }) {
  /** A field's key while it's edited, or true while one is added. */
  const [open, setOpen] = useState<string | true>();
  const canManage = useCan("metadata.manage");
  const typeName = useTypeName();
  const close = () => setOpen(undefined);

  return (
    <div className="grid gap-3">
      <div className="flex items-center justify-between gap-4">
        <h2 className="font-semibold">Fields</h2>
        {canManage && open === undefined && (
          <Button size="sm" onClick={() => setOpen(true)}>
            Add field
          </Button>
        )}
      </div>
      {open === true && <AddField type={type} onClose={close} />}
      {typeof open === "string" && <EditField key={open} type={type} fieldKey={open} onClose={close} />}
      <FieldsTable type={type} typeName={typeName} onEdit={canManage && open === undefined ? setOpen : undefined} />
    </div>
  );
}

function EditType({ typeKey, onClose }: { typeKey: string; onClose: () => void }) {
  const type = useTypeDefinition(typeKey);
  const update = useUpdateType(typeKey);
  if (type.isPending) return <p role="status" className="text-muted-foreground">Loading…</p>;
  if (type.isError) return <Failure message={type.error.message} />;
  return (
    <Card className="grid gap-4">
      <Failure message={saveError(update.error, "type")} />
      <EditTypeForm
        key={type.data.etag}
        type={type.data.type}
        submitting={update.isPending}
        serverErrors={fieldErrors(update.error)}
        onSubmit={(request) => update.mutate({ request, etag: type.data.etag }, { onSuccess: onClose })}
        onCancel={onClose}
      />
    </Card>
  );
}

export function TypePage({ typeKey }: { typeKey: string }) {
  const type = useType(typeKey);
  const types = useTypes();
  const typeName = useTypeName();
  const canManage = useCan("metadata.manage");
  const [editing, setEditing] = useState(false);
  if (type.isPending) return <p role="status" className="text-muted-foreground">Loading…</p>;
  if (type.isError) {
    return (
      <p role="alert" className="text-destructive">
        {type.error.message}
      </p>
    );
  }
  const current = type.data;
  const derived = (types.data ?? []).filter((t) => t.parentKey === current.key);
  return (
    <section className="grid gap-6">
      <div className="flex items-start justify-between gap-4">
        <div className="grid gap-1">
          <h1 className="flex flex-wrap items-center gap-2 text-xl font-semibold">
            {current.name}
            <Badge tone={current.isCore ? "neutral" : "accent"}>{current.isCore ? "Built in" : "Yours"}</Badge>
            {current.isAbstract && <Badge>Groups others</Badge>}
          </h1>
          <p className="font-mono text-xs text-muted-foreground">{current.key}</p>
          {current.description && <p className="text-sm">{current.description}</p>}
          {current.parentKey && (
            <p className="text-sm text-muted-foreground">
              Derived from{" "}
              <Link to="/types/$key" params={{ key: current.parentKey }} className={link}>
                {typeName(current.parentKey)}
              </Link>
            </p>
          )}
          {derived.length > 0 && (
            <p className="text-sm text-muted-foreground">
              Types derived from it:{" "}
              {derived.map((t, i) => (
                <span key={t.key}>
                  {i > 0 && ", "}
                  <Link to="/types/$key" params={{ key: t.key }} className={link}>
                    {t.name}
                  </Link>
                </span>
              ))}
            </p>
          )}
        </div>
        {canManage && (
          <div className="flex shrink-0 gap-2">
            {!current.isCore && !editing && (
              <Button variant="outline" onClick={() => setEditing(true)}>
                Edit
              </Button>
            )}
            <Link to="/types/new" search={{ parent: current.key }} className="inline-flex h-9 shrink-0 items-center rounded-md border border-border px-4 text-sm font-medium hover:bg-muted">
              Derive a type
            </Link>
          </div>
        )}
      </div>
      {editing && <EditType typeKey={current.key} onClose={() => setEditing(false)} />}
      <Warnings warnings={current.warnings} />
      <Fields type={current} />
      {current.family === "WorkItem" && <LifecycleSection type={current} />}
      <RulesSection type={current} />
    </section>
  );
}
