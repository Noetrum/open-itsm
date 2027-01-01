import { useState, type ReactNode } from "react";
import type { NoteVisibility } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { confirmAction } from "@/components/ui/confirm";
import { Select } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { BulkUpdateForm, type BulkUpdateOptions } from "@/workItemCommands/BulkUpdateForm";
import { CommandNoteField } from "@/workItemCommands/CommandNoteField";
import { EarlierRuns, type EarlierRunsProps } from "@/workItemCommands/EarlierRuns";
import { PatchSummary } from "@/workItemCommands/PatchSummary";
import { workItemCommandError } from "@/workItemCommands/workItemCommandModel";
import { useTypeName } from "@/workItems/useTypeNames";

export interface BulkCommand {
  key: string;
  typeKey: string;
  name: string;
  patch: Record<string, unknown>;
  /** Only work item commands offer a note. */
  noteTemplate?: string | null;
  noteVisibility?: NoteVisibility;
}

interface Step<T> {
  data: T | undefined;
  error: Error | null;
  isPending: boolean;
  reset: () => void;
}

export interface BulkPreview {
  total: number;
  items: { id: string; label: ReactNode }[];
  otherType: number;
  notAllowed: number;
  /** Something to know before running it. */
  warning?: string;
}

export interface BulkResult {
  applied: number;
  skipped: number;
  items: { id: string; label: ReactNode; outcome: string; reason: string | null }[];
  /** What to undo it by; null when it changed nothing. */
  runId?: string | null;
}

export interface BulkCommandPanelProps {
  commands?: readonly BulkCommand[] | undefined;
  /** Sets fields chosen here and now, instead of running one of the commands. */
  update?: BulkUpdateOptions;
  /** Asks what a command would be run on: these ids, or everything the list shows when null. */
  preview: Step<BulkPreview> & { start: (command: BulkCommand, ids: readonly string[] | null, onSuccess: () => void) => void };
  run: Step<BulkResult> & { start: (command: BulkCommand, ids: string[], note: string | null, onSuccess: () => void) => void };
  /** For people who may undo: puts back what a run changed. */
  undo?: (Step<BulkResult> & { start: (runId: string) => void; runs: EarlierRunsProps["runs"] }) | undefined;
  noun: string;
  plural: string;
  /** The ticked items. */
  selected: readonly string[];
  onClearSelection: () => void;
  onClose: () => void;
}

/**
 * Runs a command, or a one-off update, on the ticked items or on everything the search matches. The server first says which items that
 * is; only those are then changed, so what's confirmed is what's run even if the search matches more by then.
 */
export function BulkCommandPanel({ commands, update, preview, run, undo, noun, plural, selected, onClearSelection, onClose }: BulkCommandPanelProps) {
  const typeName = useTypeName();
  const items = (count: number) => (count === 1 ? `1 ${noun}` : `${count} ${plural}`);
  const [key, setKey] = useState("");
  const [target, setTarget] = useState<"selected" | "all">(selected.length > 0 ? "selected" : "all");
  const [checked, setChecked] = useState<{ command: BulkCommand; note: string } | null>(null);

  const command = commands?.find((c) => c.key === key);
  const undoable = run.data?.runId ? { runId: run.data.runId, applied: run.data.applied } : null;
  const error = preview.error ?? run.error ?? undo?.error;

  function check(command: BulkCommand | undefined) {
    if (!command) return;
    run.reset();
    preview.start(command, target === "selected" ? selected : null, () => setChecked({ command, note: command.noteTemplate ?? "" }));
  }

  function confirm() {
    if (!checked || !preview.data) return;
    const note = checked.note.trim();
    run.start(checked.command, preview.data.items.map((i) => i.id), note === "" ? null : note, onClearSelection);
  }

  function back() {
    setChecked(null);
    preview.reset();
    run.reset();
    undo?.reset();
  }

  async function startUndo(runId: string, name: string, count: number) {
    const confirmed = await confirmAction({
      title: `Undo “${name}” on ${items(count)}?`,
      description: "Each gets back the values it had before. Anything changed again since stays as it is, and so do notes.",
      action: "Undo",
      destructive: false,
    });
    if (confirmed) undo?.start(runId);
  }

  const targetInput = (
    <div className="grid gap-1.5">
      <Label htmlFor="bulkTarget">{update ? "Change" : "Run on"}</Label>
      <Select id="bulkTarget" value={target} onChange={(e) => setTarget(e.target.value as "selected" | "all")}>
        <option value="selected">The selected ones ({selected.length})</option>
        <option value="all">Everything this search matches</option>
      </Select>
    </div>
  );
  const chosen = checked && update ? "The update" : `“${checked?.command.name}”`;

  return (
    <section aria-label={update ? "Bulk update" : "Run a command"} className="grid gap-3 rounded-lg border bg-background p-4 text-sm shadow-sm">
      {undo?.data ? (
        <>
          <p role="status">
            {undo.data.applied === 0 ? "Nothing was put back." : `${items(undo.data.applied)} ${undo.data.applied === 1 ? "was" : "were"} put back.`}
            {undo.data.skipped > 0 && ` ${items(undo.data.skipped)} ${undo.data.skipped === 1 ? "was" : "were"} skipped.`}
          </p>
          <ResultReasons label="Left as they are" items={undo.data.items.filter((i) => i.reason)} />
          <div className="flex gap-2">
            <Button size="sm" onClick={onClose}>
              Done
            </Button>
            <Button size="sm" variant="outline" onClick={back}>
              Back
            </Button>
          </div>
        </>
      ) : run.data && checked ? (
        <>
          <p role="status">
            {chosen} was applied to {items(run.data.applied)}.{run.data.skipped > 0 && ` ${items(run.data.skipped)} ${run.data.skipped === 1 ? "was" : "were"} skipped:`}
          </p>
          {run.data.skipped > 0 && (
            <ResultReasons label="Skipped" items={run.data.items.filter((i) => i.outcome === "Skipped")} />
          )}
          <div className="flex gap-2">
            <Button size="sm" onClick={onClose}>
              Done
            </Button>
            <Button size="sm" variant="outline" onClick={back}>
              {update ? "Update again" : "Run another"}
            </Button>
            {undo && undoable && (
              <Button size="sm" variant="outline" disabled={undo.isPending} onClick={() => void startUndo(undoable.runId, checked.command.name, undoable.applied)}>
                {undo.isPending ? "Undoing…" : "Undo"}
              </Button>
            )}
          </div>
        </>
      ) : checked && preview.data ? (
        <form
          aria-label={`Run ${checked.command.name}`}
          className="grid gap-3"
          onSubmit={(e) => {
            e.preventDefault();
            confirm();
          }}
        >
          <div className="grid gap-1">
            <p role="status" className="font-medium">
              {preview.data.items.length === 0
                ? `${chosen} can't be ${update ? "made" : "run"} on any of the ${items(preview.data.total)}.`
                : `${chosen} will be ${update ? "made" : "run"} on ${items(preview.data.items.length)}${preview.data.items.length < preview.data.total ? ` of ${preview.data.total}` : ""}.`}
            </p>
            {Object.keys(checked.command.patch).length > 0 && (
              <p>
                Sets <PatchSummary typeKey={checked.command.typeKey} patch={checked.command.patch} />
              </p>
            )}
            {update && checked.note.trim() !== "" && preview.data.items.length > 0 && (
              <div className="grid gap-1">
                <p className={checked.command.noteVisibility === "Public" ? "font-medium" : undefined}>
                  {checked.command.noteVisibility === "Public" ? "Adds a public note, which the requester sees:" : "Adds an internal note:"}
                </p>
                <blockquote tabIndex={0} aria-label="Note to add" className="max-h-40 overflow-y-auto border-l-2 pl-3 break-words whitespace-pre-wrap">
                  {checked.note.trim()}
                </blockquote>
              </div>
            )}
            {preview.data.otherType > 0 && <p className="text-muted-foreground">Left out: {items(preview.data.otherType)} of {update ? "another type" : <>a type this command isn&apos;t for</>}.</p>}
            {preview.data.notAllowed > 0 && <p className="text-muted-foreground">Left out: {items(preview.data.notAllowed)} you can&apos;t change.</p>}
            {preview.data.warning && <p>{preview.data.warning}</p>}
          </div>
          {preview.data.items.length > 0 && (
            <>
              <p className="text-xs text-muted-foreground">Any that refuse it, because of their status or a rule for example, are skipped and listed afterwards.</p>
              <ul aria-label={`${plural.charAt(0).toUpperCase()}${plural.slice(1)} to change`} tabIndex={0} className="grid max-h-48 gap-1 overflow-y-auto rounded-md border p-2">
                {preview.data.items.map((i) => (
                  <li key={i.id}>
                    {i.label}
                  </li>
                ))}
              </ul>
              {!update && checked.command.noteTemplate && <CommandNoteField command={checked.command} value={checked.note} onChange={(note) => setChecked({ ...checked, note })} />}
            </>
          )}
          <div className="flex gap-2">
            {preview.data.items.length > 0 && (
              <Button type="submit" size="sm" disabled={run.isPending}>
                {run.isPending ? (update ? "Updating…" : "Running…") : `${update ? "Update" : "Run on"} ${items(preview.data.items.length)}`}
              </Button>
            )}
            <Button type="button" size="sm" variant="outline" disabled={run.isPending} onClick={back}>
              Back
            </Button>
          </div>
        </form>
      ) : update ? null : (
        <form
          aria-label="Choose a command"
          className="flex flex-wrap items-end gap-3"
          onSubmit={(e) => {
            e.preventDefault();
            check(command);
          }}
        >
          <div className="grid gap-1.5">
            <Label htmlFor="bulkCommand">Command</Label>
            <Select id="bulkCommand" value={key} required onChange={(e) => setKey(e.target.value)}>
              <option value="">Choose…</option>
              {commands?.map((c) => (
                <option key={c.key} value={c.key}>
                  {typeName(c.typeKey)}: {c.name}
                </option>
              ))}
            </Select>
          </div>
          {targetInput}
          <Button type="submit" disabled={preview.isPending || !command || (target === "selected" && selected.length === 0)}>
            {preview.isPending ? "Checking…" : "Check"}
          </Button>
          <Button type="button" variant="ghost" onClick={onClose}>
            Cancel
          </Button>
          <p className="basis-full text-xs text-muted-foreground">Nothing changes until you&apos;ve seen which {plural} it would be run on.</p>
        </form>
      )}
      {update && (
        // Kept while the check is shown, so going back finds what was filled in.
        <div className={checked || undo?.data ? "hidden" : undefined}>
          <BulkUpdateForm {...update} plural={plural} checking={preview.isPending} disabled={target === "selected" && selected.length === 0} target={targetInput} onCheck={check} onCancel={onClose} />
        </div>
      )}
      {undo && !checked && !undo.data && (
        <EarlierRuns runs={undo.runs} items={items} disabled={undo.isPending} onUndo={(earlier) => void startUndo(earlier.id, earlier.name, earlier.left)} />
      )}
      {error && (
        <p role="alert" className="text-destructive">
          {workItemCommandError(error)}
        </p>
      )}
    </section>
  );
}

/** Items with why they were skipped, or what was left as it is. */
function ResultReasons({ label, items }: { label: string; items: BulkResult["items"] }) {
  if (items.length === 0) return null;
  return (
    <ul aria-label={label} className="grid max-h-60 gap-1 overflow-y-auto" tabIndex={0}>
      {items.map((i) => (
        <li key={i.id}>
          {i.label}: {i.reason}
        </li>
      ))}
    </ul>
  );
}
