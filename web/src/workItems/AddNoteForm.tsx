import { useState, type FormEvent } from "react";
import type { Schemas } from "@/api/client";
import { fieldErrors } from "@/api/problems";
import { useAddNote } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Label } from "@/components/ui/label";

type Visibility = Schemas["NoteVisibility"];

const maxLength = 32_000;

/**
 * Adds a note. People who may write internal notes start on Internal, so an accidental send doesn't reach the
 * requester; everyone else can only reply publicly.
 */
export function AddNoteForm({ workItemId, canWriteInternal }: { workItemId: string; canWriteInternal: boolean }) {
  const addNote = useAddNote(workItemId);
  const [body, setBody] = useState("");
  const [visibility, setVisibility] = useState<Visibility>(canWriteInternal ? "Internal" : "Public");

  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (body.trim() === "") return;
    addNote.mutate({ body, visibility }, { onSuccess: () => setBody("") });
  };

  const errors = fieldErrors(addNote.error);
  const error = errors.body ?? errors.visibility ?? addNote.error?.message;

  return (
    <form onSubmit={submit} className="grid gap-2" aria-label="Add a note">
      <Label htmlFor="note-body">{visibility === "Public" ? "Reply to the requester" : "Internal note"}</Label>
      <textarea
        id="note-body"
        value={body}
        maxLength={maxLength}
        rows={4}
        onChange={(event) => setBody(event.target.value)}
        className="rounded-md border border-border bg-background p-2 text-sm"
      />
      {error && (
        <p role="alert" className="text-sm text-destructive">
          {error}
        </p>
      )}
      <div className="flex items-center gap-4">
        {canWriteInternal && (
          <fieldset className="flex gap-3 text-sm">
            <legend className="sr-only">Who can see it</legend>
            {(["Internal", "Public"] as const).map((option) => (
              <label key={option} className="flex items-center gap-1">
                <input type="radio" name="visibility" value={option} checked={visibility === option} onChange={() => setVisibility(option)} />
                {option === "Internal" ? "Internal" : "Public (requester sees it)"}
              </label>
            ))}
          </fieldset>
        )}
        <Button type="submit" className="ml-auto" disabled={addNote.isPending || body.trim() === ""}>
          {addNote.isPending ? "Saving…" : visibility === "Public" ? "Send reply" : "Add note"}
        </Button>
      </div>
    </form>
  );
}
