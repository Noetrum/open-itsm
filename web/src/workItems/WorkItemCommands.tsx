import { useState } from "react";
import { useRunWorkItemCommand, useWorkItemCommandsForType, type WorkItemCommand } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { CommandNoteField } from "@/workItemCommands/CommandNoteField";
import { workItemCommandError } from "@/workItemCommands/workItemCommandModel";
import { t } from "@/i18n/i18n";

type Failure = { action: WorkItemCommand; message: string };

/**
 * One-click edits configured for the item's type and open to the person's roles, run as them with the item's ETag.
 * A command with a note opens it for editing first; the edit and the note are saved together.
 */
export function WorkItemCommands({ workItemId, typeKey, etag }: { workItemId: string; typeKey: string; etag: string | undefined }) {
  const actions = useWorkItemCommandsForType(typeKey);
  const command = useRunWorkItemCommand(workItemId);
  const [drafting, setDrafting] = useState<{ action: WorkItemCommand; note: string } | null>(null);
  const [failure, setFailure] = useState<Failure | null>(null);

  if (!actions.data || actions.data.length === 0) return null;
  const busy = command.isPending;

  const run = (action: WorkItemCommand, note: string) => {
    setFailure(null);
    command.mutate(
      { key: action.key, etag, note: note.trim() === "" ? null : note.trim() },
      {
        onSuccess: () => setDrafting(null),
        onError: (error) => setFailure({ action, message: t("“{name}” wasn't applied. {problem}", { name: action.name, problem: workItemCommandError(error) }) }),
      },
    );
  };

  const click = (action: WorkItemCommand) => {
    if (action.noteTemplate) setDrafting({ action, note: action.noteTemplate });
    else run(action, "");
  };

  return (
    <div className="grid gap-2">
      <div role="group" aria-label={t("Commands")} className="flex flex-wrap items-center gap-2">
        <span className="text-xs font-medium text-muted-foreground">{t("Commands")}</span>
        {actions.data.map((action) => (
          <Button key={action.key} variant="outline" size="sm" disabled={busy || drafting !== null} onClick={() => click(action)}>
            {busy && command.variables.key === action.key ? t("Applying…") : action.name}
          </Button>
        ))}
      </div>
      {drafting && (
        <form
          aria-label={t("Note for {name}", { name: drafting.action.name })}
          className="grid gap-2 rounded-md border p-3"
          onSubmit={(e) => {
            e.preventDefault();
            run(drafting.action, drafting.note);
          }}
        >
          <CommandNoteField command={drafting.action} value={drafting.note} onChange={(note) => setDrafting({ ...drafting, note })} />
          <div className="flex gap-2">
            <Button type="submit" size="sm" disabled={busy}>
              {busy ? t("Applying…") : t("Apply “{name}”", { name: drafting.action.name })}
            </Button>
            <Button type="button" size="sm" variant="outline" disabled={busy} onClick={() => setDrafting(null)}>
              {t("Cancel")}
            </Button>
          </div>
        </form>
      )}
      {failure && (
        <p role="alert" className="text-sm text-destructive">
          {failure.message}
        </p>
      )}
    </div>
  );
}
