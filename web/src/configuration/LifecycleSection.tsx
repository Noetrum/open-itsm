import { Link } from "@tanstack/react-router";
import { useState } from "react";
import { useCan } from "@/access/useCan";
import type { ResolvedType } from "@/api/client";
import { useValueLists } from "@/api/catalog";
import { useDeleteLifecycle, useLifecycle, useSetLifecycle } from "@/api/configuration";
import { fieldErrors } from "@/api/problems";
import { Button } from "@/components/ui/button";
import { Card, CardTitle } from "@/components/ui/card";
import { HelpLink } from "@/help/HelpLink";
import { useTypeName } from "@/workItems/useTypeNames";
import { LifecycleForm } from "./LifecycleForm";
import { saveError } from "./saveError";
import { TransitionsTable } from "./TransitionsTable";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { confirmAction } from "@/components/ui/confirm";
import { rich, shipped, t } from "@/i18n/i18n";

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

  if (lifecycle.isPending) return <Loading />;
  if (lifecycle.isError) {
    return (
      <ErrorMessage onRetry={() => void lifecycle.refetch()}>{lifecycle.error.message}</ErrorMessage>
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
        <CardTitle>
          {t("Lifecycle")} <HelpLink topic="lifecycles" />
        </CardTitle>
        {canManage && !editing && (
          <div className="flex gap-2">
            {isOwn && (
              <Button
                size="sm"
                variant="destructive-outline"
                disabled={remove.isPending}
                onClick={async () => {
                  if (await confirmAction({ title: t("Remove {name}'s own lifecycle?", { name: shipped(type.name) }), description: t("It then follows the type it's derived from. Records in a status that lifecycle doesn't have can be moved to any of its statuses."), action: t("Remove lifecycle") })) {
                    remove.mutate({ etag });
                  }
                }}
              >
                {t("Remove")}
              </Button>
            )}
            <Button
              size="sm"
              onClick={() => {
                remove.reset();
                setEditing(true);
              }}
            >
              {isOwn ? t("Edit lifecycle") : t("Give it its own lifecycle")}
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
          t("Types derived from this one follow it too, unless they have their own.")
        ) : current.isCore ? (
          t("Follows the lifecycle that comes with Noetrum.")
        ) : (
          rich("Follows the lifecycle of {type}.", {
            type: (
              <Link to="/types/$key" params={{ key: current.declaredOn }} className={link}>
                {typeName(current.declaredOn)}
              </Link>
            ),
          })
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
            {rich("Statuses from {list}. New records start as {status}.", {
              list: (
                <Link to="/lists/$key" params={{ key: current.statusListKey }} className={link}>
                  {shipped(lists.data?.find((l) => l.key === current.statusListKey)?.name ?? current.statusListKey)}
                </Link>
              ),
              status: <strong className="font-medium">{shipped(current.statuses.find((s) => s.key === current.initialStatus)?.label ?? current.initialStatus)}</strong>,
            })}
          </p>
          <TransitionsTable statuses={current.statuses} transitions={current.transitions} />
        </>
      )}
    </div>
  );
}
