import { Link } from "@tanstack/react-router";
import { useState } from "react";
import { useChangeWorkItemRelation, useWorkItemRelations, useWorkItems, type WorkItemRelationKind } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Card, CardTitle } from "@/components/ui/card";
import { Select } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { kindsFrom, relationPhrase } from "./relationModel";
import { listError } from "@/search/searchText";
import { SearchBox } from "./SearchBox";
import { StatusBadge } from "./WorkItemBadges";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { shipped, t } from "@/i18n/i18n";

interface WorkItemRelationsProps {
  workItemId: string;
  coreTypeKey: string;
  /** Only shapes the UI; the server checks edit rights on this item and read access to the other. */
  canEdit: boolean;
}

/** Problems, changes and other work items related to this one. */
export function WorkItemRelations({ workItemId, coreTypeKey, canEdit }: WorkItemRelationsProps) {
  const relations = useWorkItemRelations(workItemId);
  const change = useChangeWorkItemRelation(workItemId);
  const kinds = kindsFrom(coreTypeKey);
  const [adding, setAdding] = useState(false);
  const [kind, setKind] = useState<WorkItemRelationKind>(kinds[0].kind);
  const [q, setQ] = useState("");
  const target = kinds.find((k) => k.kind === kind)?.targetCoreType;
  const found = useWorkItems(target ? JSON.stringify({ "==": [{ var: "coreTypeKey" }, target] }) : undefined, q, { enabled: q !== "" });
  const linked = new Set((relations.data ?? []).map((r) => r.other.id));
  const candidates = (found.data?.pages.flatMap((p) => p.items) ?? []).filter((i) => i.id !== workItemId && !linked.has(i.id)).slice(0, 10);

  return (
    <Card className="grid gap-3">
      <div className="flex items-center justify-between gap-2">
        <CardTitle>{t("Related work items")}</CardTitle>
        {canEdit && !adding && (
          <Button size="sm" variant="outline" onClick={() => setAdding(true)}>
            {t("Add")}
          </Button>
        )}
      </div>
      {relations.isError ? (
        <ErrorMessage onRetry={() => void relations.refetch()}>{relations.error.message}</ErrorMessage>
      ) : relations.isPending ? (
        <Loading />
      ) : relations.data.length === 0 ? (
        <p className="text-sm text-muted-foreground">{t("None.")}</p>
      ) : (
        <ul className="grid gap-3">
          {relations.data.map((relation) => (
            <li key={relation.id} className="flex flex-wrap items-center gap-2 text-sm">
              <span className="basis-full text-xs font-medium text-muted-foreground">{relationPhrase(relation)}</span>
              <Link to="/work-items/$id" params={{ id: relation.other.id }} className="font-mono text-primary underline-offset-4 hover:underline">
                {relation.other.number}
              </Link>
              <span className="min-w-0 break-words">{relation.other.title}</span>
              <StatusBadge label={relation.other.statusLabel} stateCategory={relation.other.stateCategory} />
              {relation.other.knownError && <span className="rounded bg-amber-100 px-1.5 text-xs text-amber-900 dark:bg-amber-900/40 dark:text-amber-100">{shipped("Known error")}</span>}
              {canEdit && (
                <Button size="sm" variant="ghost" className="ml-auto" disabled={change.isPending} onClick={() => change.mutate({ relationId: relation.id })}>
                  {t("Remove")}
                </Button>
              )}
              {relation.other.workaround && (
                <p className="basis-full whitespace-pre-wrap text-xs text-muted-foreground">
                  <span className="font-medium text-foreground">{t("Workaround:")}</span> {relation.other.workaround}
                </p>
              )}
            </li>
          ))}
        </ul>
      )}
      {adding && (
        <div className="grid gap-3 rounded-md border border-border p-3">
          <div className="grid gap-1.5 sm:max-w-xs">
            <Label htmlFor={`relation-kind-${workItemId}`}>{t("Relation")}</Label>
            <Select id={`relation-kind-${workItemId}`} value={kind} onChange={(e) => setKind(kinds.find((k) => k.kind === e.target.value)?.kind ?? kind)}>
              {kinds.map((k) => (
                <option key={k.kind} value={k.kind}>
                  {k.label}
                </option>
              ))}
            </Select>
          </div>
          <SearchBox id={`relation-search-${workItemId}`} label={t("Find a work item")} placeholder={t("Number or words")} onSearch={setQ} />
          {q !== "" &&
            (found.isError ? (
              <ErrorMessage onRetry={() => void found.refetch()}>{listError(found.error)}</ErrorMessage>
            ) : found.isPending ? (
              <p className="text-sm text-muted-foreground">{t("Searching…")}</p>
            ) : candidates.length === 0 ? (
              <p className="text-sm text-muted-foreground">{t("No matching work items.")}</p>
            ) : (
              <ul className="grid gap-1">
                {candidates.map((item) => (
                  <li key={item.id} className="flex items-center justify-between gap-2 text-sm">
                    <span>
                      <span className="mr-2 font-mono text-muted-foreground">{item.number}</span>
                      {item.title}
                    </span>
                    <Button
                      size="sm"
                      variant="outline"
                      disabled={change.isPending}
                      onClick={() => change.mutate({ kind, targetId: item.id }, { onSuccess: () => setAdding(false) })}
                    >
                      {t("Select")}
                    </Button>
                  </li>
                ))}
              </ul>
            ))}
          <div>
            <Button size="sm" variant="ghost" onClick={() => setAdding(false)}>
              {t("Cancel")}
            </Button>
          </div>
        </div>
      )}
      {change.isError && (
        <ErrorMessage>{change.error.message}</ErrorMessage>
      )}
    </Card>
  );
}
