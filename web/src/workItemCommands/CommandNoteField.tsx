import { Textarea } from "@/components/ui/input";
import type { BulkCommand } from "@/workItemCommands/BulkCommandPanel";
import { workItemCommandLimits } from "@/workItemCommands/workItemCommandModel";

/** The note a command offers, for the person running it to edit or clear. */
export function CommandNoteField({ command, value, onChange }: { command: Pick<BulkCommand, "patch" | "noteVisibility">; value: string; onChange: (note: string) => void }) {
  const noteOnly = Object.keys(command.patch).length === 0;
  return (
    <label className="grid gap-1.5 text-sm font-semibold text-label">
      {command.noteVisibility === "Public" ? "Public note (the requester sees it)" : "Internal note"}
      <Textarea className="min-h-20" value={value} required={noteOnly} maxLength={workItemCommandLimits.note} onChange={(e) => onChange(e.target.value)} />
      <span className="text-xs text-muted-foreground">{noteOnly ? "This command only adds the note." : "Edit it, or clear it to run the command without a note."}</span>
    </label>
  );
}
