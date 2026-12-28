import { Link } from "@tanstack/react-router";
import { useState } from "react";
import { useCan } from "@/access/useCan";
import type { ResolvedType } from "@/api/client";
import { useValueLists } from "@/api/catalog";
import { useDeleteLifecycle, useLifecycle, useSetLifecycle } from "@/api/configuration";
import { fieldErrors } from "@/api/problems";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { HelpLink } from "@/help/HelpLink";
import { useTypeName } from "@/workItems/useTypeNames";
import { LifecycleForm } from "./LifecycleForm";
import { saveError } from "./saveError";
import { TransitionsTable } from "./TransitionsTable";

const link = "underline underline-offset-4";

/** A work item type's lifecycle: its own, which can be changed or removed, or the one it inherits, which can be replaced. */
export function LifecycleSection({ type }: { type: ResolvedType }) {
  const [editing, setEditing] = useState(false);
  const canManage = useCan("metadata.manage");
  const typeName = useTypeName();
  const lists = useValueLists();
  const lifecycle = useLifecycle(type.key);
  const save = useSetLifecycle(type.key);
  const remove = useDeleteLifecycle(type.key);

  if (lifecycle.isPending) return <p role="status" className="text-muted-foreground">Loading…</p>;
  if (lifecycle.isError) {
    return (
      <p role="alert" className="text-destructive">
        {lifecycle.error.message}
      </p>
    );
  }
  const { lifecycle: current, etag } = lifecycle.data;
  const isOwn = etag !== undefined;
  const general = saveError(save.error, "lifecycle") ?? saveError(remove.error, "lifecycle");
  const close = () => {
    setEditing(false);
    save.reset();
  };

  return (
    <div className="grid gap-3">
      <div className="flex items-center justify-between gap-4">
        <h2 className="font-semibold">
          Lifecycle <HelpLink topic="lifecycles" />
        </h2>
        {canManage && !editing && (
          <div className="flex gap-2">
            {isOwn && (
              <Button
                size="sm"
                variant="outline"
                disabled={remove.isPending}
                onClick={() => {
                  if (window.confirm(`Remove ${type.name}'s own lifecycle? It then follows the type it's derived from. Records in a status that lifecycle doesn't have can be moved to any of its statuses.`)) {
                    remove.mutate({ etag });
                  }
                }}
              >
                Remove
              </Button>
            )}
            <Button
              size="sm"
              onClick={() => {
                remove.reset();
                setEditing(true);
              }}
            >
              {isOwn ? "Edit lifecycle" : "Give it its own lifecycle"}
            </Button>
          </div>
        )}
      </div>
      {general && (
        <p role="alert" className="text-sm text-destructive">
          {general}
        </p>
      )}
      <p className="text-sm text-muted-foreground">
        {isOwn ? (
          "Types derived from this one follow it too, unless they have their own."
        ) : current.isCore ? (
          "Follows the lifecycle that comes with Noetrum."
        ) : (
          <>
            Follows the lifecycle of{" "}
            <Link to="/types/$key" params={{ key: current.declaredOn }} className={link}>
              {typeName(current.declaredOn)}
            </Link>
            .
          </>
        )}
      </p>
      {editing ? (
        <Card>
          <LifecycleForm
            // Reloaded after someone else's change, it starts from what they saved.
            key={etag ?? "inherited"}
            initial={current}
            lists={lists.data ?? []}
            submitting={save.isPending}
            serverErrors={fieldErrors(save.error)}
            onSubmit={(request) => save.mutate({ lifecycle: request, etag }, { onSuccess: close })}
            onCancel={close}
          />
        </Card>
      ) : (
        <>
          <p className="text-sm">
            Statuses from{" "}
            <Link to="/lists/$key" params={{ key: current.statusListKey }} className={link}>
              {lists.data?.find((l) => l.key === current.statusListKey)?.name ?? current.statusListKey}
            </Link>
            . New records start as <strong className="font-medium">{current.statuses.find((s) => s.key === current.initialStatus)?.label ?? current.initialStatus}</strong>.
          </p>
          <TransitionsTable statuses={current.statuses} transitions={current.transitions} />
        </>
      )}
    </div>
  );
}
