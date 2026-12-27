import { Link } from "@tanstack/react-router";
import { useState } from "react";
import { useMyWorkItemCommands, usePreviewWorkItemCommand, useRunWorkItemCommandOnMany, type WorkItemCommand } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Select } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { CommandNoteField } from "@/workItemCommands/CommandNoteField";
import { PatchSummary } from "@/workItemCommands/PatchSummary";
import { workItemCommandError } from "@/workItemCommands/workItemCommandModel";
import { useTypeName } from "@/workItems/useTypeNames";

const items = (count: number) => (count === 1 ? "1 work item" : `${count} work items`);

interface BulkCommandsProps {
  /** The ticked items. */
  selected: readonly string[];
  /** The list's own search, for running on everything it matches. */
  filter: string | undefined;
  search: string | undefined;
  onClearSelection: () => void;
  onClose: () => void;
}

/**
 * Runs a command on the ticked items, or on everything the search matches. The server first says which items that
 * is; only those are then changed, so what's confirmed is what's run even if the search matches more by then.
 */
export function BulkCommands({ selected, filter, search, onClearSelection, onClose }: BulkCommandsProps) {
  const commands = useMyWorkItemCommands();
  const typeName = useTypeName();
  const preview = usePreviewWorkItemCommand();
  const run = useRunWorkItemCommandOnMany();
  const [key, setKey] = useState("");
  const [target, setTarget] = useState<"selected" | "all">(selected.length > 0 ? "selected" : "all");
  const [checked, setChecked] = useState<{ command: WorkItemCommand; note: string } | null>(null);

  const command = commands.data?.find((c) => c.key === key);
  const error = preview.error ?? run.error;

  function check() {
    if (!command) return;
    run.reset();
    preview.mutate(
      { key: command.key, request: target === "selected" ? { workItemIds: [...selected] } : { filter: filter ?? null, q: search ?? null } },
      { onSuccess: () => setChecked({ command, note: command.noteTemplate ?? "" }) },
    );
  }

  function confirm() {
    if (!checked || !preview.data) return;
    const note = checked.note.trim();
    run.mutate({ key: checked.command.key, request: { workItemIds: preview.data.items.map((i) => i.id), note: note === "" ? null : note } }, { onSuccess: onClearSelection });
  }

  function back() {
    setChecked(null);
    preview.reset();
    run.reset();
  }

  return (
    <section aria-label="Run a command" className="grid gap-3 rounded-lg border p-4 text-sm">
      {run.data && checked ? (
        <>
          <p role="status">
            “{checked.command.name}” was applied to {items(run.data.applied)}.{run.data.skipped > 0 && ` ${items(run.data.skipped)} ${run.data.skipped === 1 ? "was" : "were"} skipped:`}
          </p>
          {run.data.skipped > 0 && (
            <ul aria-label="Skipped" className="grid max-h-60 gap-1 overflow-y-auto" tabIndex={0}>
              {run.data.items
                .filter((i) => i.outcome === "Skipped")
                .map((i) => (
                  <li key={i.id}>
                    {i.number ? (
                      <Link to="/work-items/$id" params={{ id: i.id }} className="font-mono text-primary underline underline-offset-4">
                        {i.number}
                      </Link>
                    ) : (
                      "A work item you can't open"
                    )}
                    : {i.reason}
                  </li>
                ))}
            </ul>
          )}
          <div className="flex gap-2">
            <Button size="sm" onClick={onClose}>
              Done
            </Button>
            <Button size="sm" variant="outline" onClick={back}>
              Run another
            </Button>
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
                ? `“${checked.command.name}” can't be run on any of the ${items(preview.data.total)}.`
                : `“${checked.command.name}” will be run on ${items(preview.data.items.length)}${preview.data.items.length < preview.data.total ? ` of ${preview.data.total}` : ""}.`}
            </p>
            {Object.keys(checked.command.patch).length > 0 && (
              <p>
                Sets <PatchSummary typeKey={checked.command.typeKey} patch={checked.command.patch} />
              </p>
            )}
            {preview.data.otherType > 0 && <p className="text-muted-foreground">Left out: {items(preview.data.otherType)} of a type this command isn&apos;t for.</p>}
            {preview.data.notAllowed > 0 && <p className="text-muted-foreground">Left out: {items(preview.data.notAllowed)} you can&apos;t change.</p>}
          </div>
          {preview.data.items.length > 0 && (
            <>
              <p className="text-xs text-muted-foreground">Any that refuse it, because of their status or a rule for example, are skipped and listed afterwards.</p>
              <ul aria-label="Work items to change" tabIndex={0} className="grid max-h-48 gap-1 overflow-y-auto rounded-md border p-2">
                {preview.data.items.map((i) => (
                  <li key={i.id}>
                    <span className="font-mono">{i.number}</span> {i.title}
                  </li>
                ))}
              </ul>
              {checked.command.noteTemplate && <CommandNoteField command={checked.command} value={checked.note} onChange={(note) => setChecked({ ...checked, note })} />}
            </>
          )}
          <div className="flex gap-2">
            {preview.data.items.length > 0 && (
              <Button type="submit" size="sm" disabled={run.isPending}>
                {run.isPending ? "Running…" : `Run on ${items(preview.data.items.length)}`}
              </Button>
            )}
            <Button type="button" size="sm" variant="outline" disabled={run.isPending} onClick={back}>
              Back
            </Button>
          </div>
        </form>
      ) : (
        <form
          aria-label="Choose a command"
          className="flex flex-wrap items-end gap-3"
          onSubmit={(e) => {
            e.preventDefault();
            check();
          }}
        >
          <div className="grid gap-1.5">
            <Label htmlFor="bulkCommand">Command</Label>
            <Select id="bulkCommand" value={key} required onChange={(e) => setKey(e.target.value)}>
              <option value="">Choose…</option>
              {commands.data?.map((c) => (
                <option key={c.key} value={c.key}>
                  {typeName(c.typeKey)}: {c.name}
                </option>
              ))}
            </Select>
          </div>
          <div className="grid gap-1.5">
            <Label htmlFor="bulkTarget">Run on</Label>
            <Select id="bulkTarget" value={target} onChange={(e) => setTarget(e.target.value as "selected" | "all")}>
              <option value="selected">The ticked ones ({selected.length})</option>
              <option value="all">Everything this search matches</option>
            </Select>
          </div>
          <Button type="submit" disabled={preview.isPending || !command || (target === "selected" && selected.length === 0)}>
            {preview.isPending ? "Checking…" : "Check"}
          </Button>
          <Button type="button" variant="ghost" onClick={onClose}>
            Cancel
          </Button>
          <p className="basis-full text-xs text-muted-foreground">Nothing changes until you&apos;ve seen which work items it would be run on.</p>
        </form>
      )}
      {error && (
        <p role="alert" className="text-destructive">
          {workItemCommandError(error)}
        </p>
      )}
    </section>
  );
}
