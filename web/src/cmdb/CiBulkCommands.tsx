import { Link } from "@tanstack/react-router";
import type { Schemas } from "@/api/client";
import { useBulkUpdateCis, useCiBulkRuns, useMyCiCommands, usePreviewCiBulkUpdate, usePreviewCiCommand, useRunCiCommandOnMany, useTypes, useUndoCiBulkRun, type CiListQuery } from "@/api/queries";
import { BulkCommandPanel } from "@/workItemCommands/BulkCommandPanel";
import { useTypeName } from "@/workItems/useTypeNames";
import { plural, t } from "@/i18n/i18n";

interface CiBulkCommandsProps {
  /** Whether they may undo, which takes the bulk update permission. */
  canUndo: boolean;
  /** Sets fields chosen now on items of this type to begin with, instead of running a command. */
  updateType?: string;
  /** The ticked items. */
  selected: readonly string[];
  /** What the list is narrowed to, for running on everything it matches. */
  query: CiListQuery;
  onClearSelection: () => void;
  onClose: () => void;
}

/** Runs a command, or a one-off update, on many configuration items. */
export function CiBulkCommands({ canUndo, updateType, query, ...panel }: CiBulkCommandsProps) {
  const updating = updateType !== undefined;
  const commands = useMyCiCommands({ enabled: !updating });
  const types = useTypes();
  const previewCommand = usePreviewCiCommand();
  const runCommand = useRunCiCommandOnMany();
  const previewUpdate = usePreviewCiBulkUpdate();
  const runUpdate = useBulkUpdateCis();
  const runs = useCiBulkRuns({ enabled: canUndo });
  const undo = useUndoCiBulkRun();
  const preview = updating ? previewUpdate : previewCommand;
  const run = updating ? runUpdate : runCommand;
  const typeName = useTypeName();
  const synced = preview.data?.items.filter((i) => i.isSynced).length ?? 0;
  return (
    <BulkCommandPanel
      {...panel}
      family="ConfigurationItem"
      commands={commands.data}
      update={updating ? { types: (types.data ?? []).filter((type) => type.family === "ConfigurationItem"), initialType: updateType, withNote: false } : undefined}
      preview={{
        ...preview,
        data: preview.data && {
          ...preview.data,
          items: preview.data.items.map((i) => ({ id: i.id, label: i.isSynced ? t("{name} ({type}, synced)", { name: i.name, type: typeName(i.typeKey) }) : `${i.name} (${typeName(i.typeKey)})` })),
          warning: synced === 0 ? undefined : plural(synced, "{count} of them is synced by an integration, whose next sync can replace the change.", "{count} of them are synced by an integration, whose next sync can replace the change."),
        },
        start: ({ key, typeKey }, ids, onSuccess) => {
          if (updating) previewUpdate.mutate({ typeKey, target: ids ?? query }, { onSuccess });
          else previewCommand.mutate({ key, target: ids ?? query }, { onSuccess });
        },
      }}
      run={{
        ...run,
        data: run.data && labelled(run.data),
        start: ({ key, typeKey, patch }, itemIds, _note, onSuccess) => {
          if (updating) runUpdate.mutate({ typeKey, itemIds, patch }, { onSuccess });
          else runCommand.mutate({ key, itemIds }, { onSuccess });
        },
      }}
      undo={canUndo ? { ...undo, data: undo.data && labelled(undo.data), start: (runId) => undo.mutate(runId), runs } : undefined}
    />
  );
}

/** The result with each item as a link. */
const labelled = (result: Schemas["CiCommandRunResult"]) => ({
  ...result,
  items: result.items.map((i) => ({
    ...i,
    label:
      i.name === null ? (
        t("An item that no longer exists")
      ) : (
        <Link to="/cmdb/$id" params={{ id: i.id }} className="text-primary underline underline-offset-4">
          {i.name}
        </Link>
      ),
  })),
});
