import { Link } from "@tanstack/react-router";
import { useMyCiCommands, usePreviewCiCommand, useRunCiCommandOnMany, type CiListQuery } from "@/api/queries";
import { BulkCommandPanel } from "@/workItemCommands/BulkCommandPanel";
import { useTypeName } from "@/workItems/useTypeNames";

interface CiBulkCommandsProps {
  /** The ticked items. */
  selected: readonly string[];
  /** What the list is narrowed to, for running on everything it matches. */
  query: CiListQuery;
  onClearSelection: () => void;
  onClose: () => void;
}

/** Runs a command on many configuration items. */
export function CiBulkCommands({ query, ...panel }: CiBulkCommandsProps) {
  const commands = useMyCiCommands();
  const preview = usePreviewCiCommand();
  const run = useRunCiCommandOnMany();
  const typeName = useTypeName();
  const synced = preview.data?.items.filter((i) => i.isSynced).length ?? 0;
  return (
    <BulkCommandPanel
      {...panel}
      noun="configuration item"
      plural="configuration items"
      commands={commands.data}
      preview={{
        ...preview,
        data: preview.data && {
          ...preview.data,
          items: preview.data.items.map((i) => ({ id: i.id, label: `${i.name} (${typeName(i.typeKey)}${i.isSynced ? ", synced" : ""})` })),
          warning: synced === 0 ? undefined : `${synced} of them ${synced === 1 ? "is" : "are"} synced by an integration, whose next sync can replace the change.`,
        },
        start: (key, ids, onSuccess) => preview.mutate({ key, target: ids ?? query }, { onSuccess }),
      }}
      run={{
        ...run,
        data: run.data && {
          ...run.data,
          items: run.data.items.map((i) => ({
            ...i,
            label:
              i.name === null ? (
                "An item that no longer exists"
              ) : (
                <Link to="/cmdb/$id" params={{ id: i.id }} className="text-primary underline underline-offset-4">
                  {i.name}
                </Link>
              ),
          })),
        },
        start: (key, itemIds, _note, onSuccess) => run.mutate({ key, itemIds }, { onSuccess }),
      }}
    />
  );
}
