import { Link } from "@tanstack/react-router";
import { useMyWorkItemCommands, usePreviewWorkItemCommand, useRunWorkItemCommandOnMany } from "@/api/queries";
import { BulkCommandPanel } from "@/workItemCommands/BulkCommandPanel";

interface BulkCommandsProps {
  /** The ticked items. */
  selected: readonly string[];
  /** The list's own search, for running on everything it matches. */
  filter: string | undefined;
  search: string | undefined;
  onClearSelection: () => void;
  onClose: () => void;
}

/** Runs a command on many work items. */
export function BulkCommands({ filter, search, ...panel }: BulkCommandsProps) {
  const commands = useMyWorkItemCommands();
  const preview = usePreviewWorkItemCommand();
  const run = useRunWorkItemCommandOnMany();
  return (
    <BulkCommandPanel
      {...panel}
      noun="work item"
      plural="work items"
      commands={commands.data}
      preview={{
        ...preview,
        data: preview.data && {
          ...preview.data,
          items: preview.data.items.map((i) => ({
            id: i.id,
            label: (
              <>
                <span className="font-mono">{i.number}</span> {i.title}
              </>
            ),
          })),
        },
        start: (key, ids, onSuccess) => preview.mutate({ key, request: ids ? { workItemIds: [...ids] } : { filter: filter ?? null, q: search ?? null } }, { onSuccess }),
      }}
      run={{
        ...run,
        data: run.data && {
          ...run.data,
          items: run.data.items.map((i) => ({
            ...i,
            label: i.number ? (
              <Link to="/work-items/$id" params={{ id: i.id }} className="font-mono text-primary underline underline-offset-4">
                {i.number}
              </Link>
            ) : (
              "A work item you can't open"
            ),
          })),
        },
        start: (key, workItemIds, note, onSuccess) => run.mutate({ key, request: { workItemIds, note } }, { onSuccess }),
      }}
    />
  );
}
