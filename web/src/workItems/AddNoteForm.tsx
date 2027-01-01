import { Lock, MessageSquare } from "lucide-react";
import { useState, type FormEvent } from "react";
import type { Schemas } from "@/api/client";
import { fieldErrors } from "@/api/problems";
import { useAddNote } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Textarea } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { t } from "@/i18n/i18n";

type Visibility = Schemas["NoteVisibility"];

const maxLength = 32_000;

/**
 * Adds a note. People who may write internal notes start on Internal, so an accidental send doesn't reach the
 * requester; everyone else can only reply publicly.
 */
export function AddNoteForm({ workItemId, canWriteInternal, onDraftChange }: { workItemId: string; canWriteInternal: boolean; onDraftChange?: (hasDraft: boolean) => void }) {
  const addNote = useAddNote(workItemId);
  const [body, setBody] = useState("");
  const [visibility, setVisibility] = useState<Visibility>(canWriteInternal ? "Internal" : "Public");

  const edit = (text: string) => {
    setBody(text);
    onDraftChange?.(text.trim() !== "");
  };

  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (body.trim() === "" || addNote.isPending) return;
    addNote.mutate({ body, visibility }, { onSuccess: () => edit("") });
  };

  const errors = fieldErrors(addNote.error);
  const error = errors.body ?? errors.visibility ?? addNote.error?.message;

  return (
    <form onSubmit={submit} className="grid gap-2" aria-label={t("Add a note")}>
      <div className="flex flex-wrap items-center justify-between gap-2">
        <Label htmlFor="note-body">{visibility === "Public" ? t("Reply to the requester") : t("Internal note")}</Label>
        {canWriteInternal && (
          <fieldset className="flex rounded-md border bg-muted p-0.5 text-sm">
            <legend className="sr-only">{t("Who can see it")}</legend>
            {(["Internal", "Public"] as const).map((option) => {
              const Icon = option === "Internal" ? Lock : MessageSquare;
              return (
                <label
                  key={option}
                  className="flex cursor-pointer items-center gap-1.5 rounded px-2.5 py-1 text-muted-foreground has-checked:bg-background has-checked:font-medium has-checked:text-foreground has-checked:shadow-sm has-focus-visible:outline-2 has-focus-visible:outline-primary"
                >
                  <input type="radio" name="visibility" value={option} className="sr-only" checked={visibility === option} onChange={() => setVisibility(option)} />
                  <Icon aria-hidden="true" className="size-3.5" />
                  {option === "Internal" ? t("Internal") : t("Public (requester sees it)")}
                </label>
              );
            })}
          </fieldset>
        )}
      </div>
      <Textarea
        id="note-body"
        value={body}
        maxLength={maxLength}
        rows={4}
        aria-describedby="note-shortcut"
        className={canWriteInternal && visibility === "Internal" ? "bg-amber-50 dark:bg-amber-950/40" : undefined}
        onChange={(event) => edit(event.target.value)}
        onKeyDown={(event) => {
          if (event.key === "Enter" && (event.ctrlKey || event.metaKey)) event.currentTarget.form?.requestSubmit();
        }}
      />
      {error && (
        <p role="alert" className="text-sm text-destructive">
          {error}
        </p>
      )}
      <div className="flex items-center gap-4">
        <p id="note-shortcut" className="text-xs text-muted-foreground">
          {t("Ctrl+Enter sends it.")}
        </p>
        <Button type="submit" className="ml-auto" disabled={addNote.isPending || body.trim() === ""}>
          {addNote.isPending ? t("Saving…") : visibility === "Public" ? t("Send reply") : t("Add note")}
        </Button>
      </div>
    </form>
  );
}
