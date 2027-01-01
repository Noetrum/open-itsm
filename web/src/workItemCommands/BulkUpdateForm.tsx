import { useState, type ReactNode } from "react";
import type { NoteVisibility } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Select, Textarea } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import type { BulkCommand } from "@/workItemCommands/BulkCommandPanel";
import { PatchBuilder } from "@/workItemCommands/PatchBuilder";
import { bulkUpdatePatch } from "@/workItemCommands/patchRows";
import { workItemCommandLimits } from "@/workItemCommands/workItemCommandModel";
import { shipped, t } from "@/i18n/i18n";

export interface BulkUpdateOptions {
  types: readonly { key: string; name: string }[];
  /** The type chosen to begin with. */
  initialType: string;
  /** Whether a note can be added to every item. */
  withNote: boolean;
}

interface BulkUpdateFormProps extends BulkUpdateOptions {
  /** Says that checking changes nothing. */
  untilChecked: string;
  checking: boolean;
  disabled: boolean;
  /** Chooses between the ticked items and the whole search. */
  target: ReactNode;
  onCheck: (update: BulkCommand) => void;
  onCancel: () => void;
}

/** Chooses the fields a bulk update sets, on items of a type and the types derived from it. */
export function BulkUpdateForm({ types, initialType, withNote, untilChecked, checking, disabled, target, onCheck, onCancel }: BulkUpdateFormProps) {
  const [typeKey, setTypeKey] = useState(initialType);
  const [patch, setPatch] = useState<{ text: string; incomplete: string | null }>({ text: "{}", incomplete: null });
  const [note, setNote] = useState("");
  const [visibility, setVisibility] = useState<NoteVisibility>("Internal");
  const parsed = bulkUpdatePatch.parse(patch.text);
  const empty = "error" in parsed || (Object.keys(parsed.patch).length === 0 && note.trim() === "");

  return (
    <form
      aria-label={t("Choose what to change")}
      className="grid gap-3"
      onSubmit={(e) => {
        e.preventDefault();
        if ("error" in parsed || empty) return;
        onCheck({ key: "", typeKey, name: t("Bulk update"), patch: parsed.patch, noteTemplate: note.trim() || null, noteVisibility: visibility });
      }}
    >
      <div className="flex flex-wrap items-end gap-3">
        {target}
        <div className="grid gap-1.5">
          <Label htmlFor="bulkType">{t("Of type")}</Label>
          <Select id="bulkType" value={typeKey} onChange={(e) => {
              setTypeKey(e.target.value);
              // The fields start again from the patch, which has no rows without a value.
              setPatch({ ...patch, incomplete: null });
            }}>
            {types.map((t) => (
              <option key={t.key} value={t.key}>
                {shipped(t.name)}
              </option>
            ))}
          </Select>
        </div>
      </div>
      <p className="text-xs text-muted-foreground">{t("Types derived from it are included. Choose a more specific type to set its own fields.")}</p>
      <PatchBuilder key={typeKey} typeKey={typeKey} dialect={bulkUpdatePatch} text={patch.text} onChange={(text, incomplete) => setPatch({ text, incomplete })} />
      {withNote && (
        <div className="grid gap-1.5">
          <Label htmlFor="bulkNote">{t("Note to add to each (optional)")}</Label>
          <Textarea id="bulkNote" value={note} maxLength={workItemCommandLimits.note} onChange={(e) => setNote(e.target.value)} />
          {note.trim() !== "" && (
            <Select aria-label={t("Who sees the note")} className="w-fit" value={visibility} onChange={(e) => setVisibility(e.target.value as NoteVisibility)}>
              <option value="Internal">{t("Internal note")}</option>
              <option value="Public">{t("Public note (the requester sees it)")}</option>
            </Select>
          )}
        </div>
      )}
      <div className="flex flex-wrap items-center gap-2">
        <Button type="submit" disabled={checking || disabled || empty || patch.incomplete !== null}>
          {checking ? t("Checking…") : t("Check")}
        </Button>
        <Button type="button" variant="ghost" onClick={onCancel}>
          {t("Cancel")}
        </Button>
        {"error" in parsed && (
          <span role="alert" className="text-xs text-destructive">
            {parsed.error}
          </span>
        )}
        {patch.incomplete && <span className="text-xs text-muted-foreground">{t("Choose a value for {field}.", { field: patch.incomplete })}</span>}
      </div>
      <p className="text-xs text-muted-foreground">{untilChecked}</p>
    </form>
  );
}
