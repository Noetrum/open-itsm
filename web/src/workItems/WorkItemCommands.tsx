import { useState } from "react";
import { useAddNote, useWorkItemCommandsForType, useUpdateWorkItem, type WorkItemCommand } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { workItemCommandError } from "@/workItemCommands/workItemCommandModel";

type Failure = { action: WorkItemCommand; message: string };

/**
 * One-click edits configured for the item's type, applied as the signed-in person with the item's ETag. An action
 * with a note opens it for editing first; the note is posted after the edit, as the person's own note.
 */
export function WorkItemCommands({ workItemId, typeKey, etag }: { workItemId: string; typeKey: string; etag: string | undefined }) {
  const actions = useWorkItemCommandsForType(typeKey);
  const update = useUpdateWorkItem(workItemId);
  const addNote = useAddNote(workItemId);
  const [drafting, setDrafting] = useState<{ action: WorkItemCommand; note: string } | null>(null);
  const [running, setRunning] = useState<WorkItemCommand | null>(null);
  const [failure, setFailure] = useState<Failure | null>(null);

  if (!actions.data || actions.data.length === 0) return null;
  const busy = running !== null;

  const run = async (action: WorkItemCommand, note: string) => {
    setRunning(action);
    setFailure(null);
    try {
      if (Object.keys(action.patch).length > 0) {
        try {
          await update.mutateAsync({ etag, patch: action.patch });
        } catch (error) {
          setFailure({ action, message: `“${action.name}” wasn't applied. ${workItemCommandError(error)}` });
          return;
        }
      }
      if (note.trim() !== "") {
        try {
          await addNote.mutateAsync({ body: note.trim(), visibility: action.noteVisibility });
        } catch (error) {
          const applied = Object.keys(action.patch).length > 0 ? `“${action.name}” was applied, but its note wasn't added. ` : `The note for “${action.name}” wasn't added. `;
          // The edit is saved, so don't offer it again (its ETag is stale now); the note can be added by hand.
          setDrafting(null);
          setFailure({ action, message: applied + workItemCommandError(error) });
          return;
        }
      }
      setDrafting(null);
    } finally {
      setRunning(null);
    }
  };

  const click = (action: WorkItemCommand) => {
    if (action.noteTemplate) setDrafting({ action, note: action.noteTemplate });
    else void run(action, "");
  };

  return (
    <div className="grid gap-2">
      <div role="group" aria-label="Commands" className="flex flex-wrap items-center gap-2">
        <span className="text-xs font-medium text-muted-foreground">Commands</span>
        {actions.data.map((action) => (
          <Button key={action.key} variant="outline" size="sm" disabled={busy || drafting !== null} onClick={() => click(action)}>
            {running?.key === action.key ? "Applying…" : action.name}
          </Button>
        ))}
      </div>
      {drafting && (
        <form
          aria-label={`Note for ${drafting.action.name}`}
          className="grid gap-2 rounded-md border p-3"
          onSubmit={(e) => {
            e.preventDefault();
            void run(drafting.action, drafting.note);
          }}
        >
          <label className="grid gap-1.5 text-sm">
            {drafting.action.noteVisibility === "Public" ? "Public note (the requester sees it)" : "Internal note"}
            <textarea
              className="min-h-20 rounded-md border bg-background p-2 text-sm"
              value={drafting.note}
              onChange={(e) => setDrafting({ ...drafting, note: e.target.value })}
            />
            <span className="text-xs text-muted-foreground">Edit it or clear it to apply the action without a note.</span>
          </label>
          <div className="flex gap-2">
            <Button type="submit" size="sm" disabled={busy}>
              {busy ? "Applying…" : `Apply “${drafting.action.name}”`}
            </Button>
            <Button type="button" size="sm" variant="outline" disabled={busy} onClick={() => setDrafting(null)}>
              Cancel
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
