import { useId, useState } from "react";
import type { Schemas } from "@/api/client";
import { Button } from "@/components/ui/button";
import { formatDateTime } from "@/lib/dates";

export interface EarlierRunsProps {
  runs: { data: readonly Schemas["BulkRunDto"][] | undefined; isError: boolean };
  /** "1 work item" or "3 work items". */
  items: (count: number) => string;
  disabled: boolean;
  onUndo: (run: { id: string; name: string; left: number }) => void;
}

/** The bulk updates and commands of the last 30 days, each with a way to undo it. */
export function EarlierRuns({ runs, items, disabled, onUndo }: EarlierRunsProps) {
  const [open, setOpen] = useState(false);
  const listId = useId();
  return (
    <div className="grid gap-2 border-t pt-3">
      <Button type="button" size="sm" variant="ghost" className="w-fit" aria-expanded={open} aria-controls={listId} onClick={() => setOpen(!open)}>
        Undo an earlier one
      </Button>
      <div id={listId} hidden={!open}>
        {runs.isError ? (
          <p role="alert" className="text-destructive">
            The earlier ones couldn&apos;t be loaded.
          </p>
        ) : !runs.data ? (
          <p>Loading…</p>
        ) : runs.data.length === 0 ? (
          <p className="text-muted-foreground">Nothing was changed in bulk in the last 30 days.</p>
        ) : (
          <ul aria-label="Earlier bulk changes" tabIndex={0} className="grid max-h-60 gap-2 overflow-y-auto">
            {runs.data.map((run) => {
              const left = run.changed - run.undone;
              const when = formatDateTime(run.startedAt);
              return (
                <li key={run.id} className="flex flex-wrap items-center justify-between gap-2 rounded-md border p-2">
                  <span>
                    <span className="font-medium">{run.name}</span> on {items(run.changed)}, {when}
                    {!run.isMine && `, by ${run.startedBy ?? "an integration"}`}
                    {run.undone > 0 && <span className="text-muted-foreground"> ({left === 0 ? "undone" : `${run.undone} undone`})</span>}
                  </span>
                  {left > 0 && (
                    <Button type="button" size="sm" variant="outline" disabled={disabled} aria-label={`Undo ${run.name} of ${when}`} onClick={() => onUndo({ id: run.id, name: run.name, left })}>
                      Undo
                    </Button>
                  )}
                </li>
              );
            })}
          </ul>
        )}
      </div>
    </div>
  );
}
