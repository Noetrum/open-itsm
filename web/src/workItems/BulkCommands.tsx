import { Link } from "@tanstack/react-router";
import { useBulkUpdateWorkItems, useMyWorkItemCommands, usePreviewWorkItemBulkUpdate, usePreviewWorkItemCommand, useRunWorkItemCommandOnMany, useTypes } from "@/api/queries";
import { BulkCommandPanel } from "@/workItemCommands/BulkCommandPanel";

interface BulkCommandsProps {
  /** Sets fields chosen now on items of this type to begin with, instead of running a command. */
  updateType?: string;
  /** The ticked items. */
  selected: readonly string[];
  /** The list's own search, for running on everything it matches. */
  filter: string | undefined;
  search: string | undefined;
  onClearSelection: () => void;
  onClose: () => void;
}

/** Runs a command, or a one-off update, on many work items. */
export function BulkCommands({ updateType, filter, search, ...panel }: BulkCommandsProps) {
  const updating = updateType !== undefined;
  const commands = useMyWorkItemCommands({ enabled: !updating });
  const types = useTypes();
  const previewCommand = usePreviewWorkItemCommand();
  const runCommand = useRunWorkItemCommandOnMany();
  const previewUpdate = usePreviewWorkItemBulkUpdate();
  const runUpdate = useBulkUpdateWorkItems();
  const preview = updating ? previewUpdate : previewCommand;
  const run = updating ? runUpdate : runCommand;
  return (
    <BulkCommandPanel
      {...panel}
      noun="work item"
      plural="work items"
      commands={commands.data}
      update={updating ? { types: (types.data ?? []).filter((t) => t.family === "WorkItem"), initialType: updateType, withNote: true } : undefined}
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
        start: ({ key, typeKey }, ids, onSuccess) => {
          const request = ids ? { workItemIds: [...ids] } : { filter: filter ?? null, q: search ?? null };
          if (updating) previewUpdate.mutate({ typeKey, ...request }, { onSuccess });
          else previewCommand.mutate({ key, request }, { onSuccess });
        },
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
        start: ({ key, typeKey, patch, noteVisibility = "Internal" }, workItemIds, note, onSuccess) => {
          if (updating) runUpdate.mutate({ typeKey, workItemIds, patch, note, noteVisibility }, { onSuccess });
          else runCommand.mutate({ key, request: { workItemIds, note } }, { onSuccess });
        },
      }}
    />
  );
}
