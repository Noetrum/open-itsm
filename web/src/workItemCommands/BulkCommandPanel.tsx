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
import type { SearchFamily } from "@/search/searchFields";
import { useTypeName } from "@/workItems/useTypeNames";
import { plural, rich, t } from "@/i18n/i18n";
import { refusal } from "@/i18n/refusals/refusals";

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

const texts: Readonly<Record<SearchFamily, { items: (count: number) => string; toChange: string; untilChecked: string; untilRun: string }>> = {
  WorkItem: {
    items: (count) => plural(count, "{count} work item", "{count} work items"),
    toChange: t("Work items to change"),
    untilChecked: t("Nothing changes until you've seen which work items would be changed."),
    untilRun: t("Nothing changes until you've seen which work items it would be run on."),
  },
  ConfigurationItem: {
    items: (count) => plural(count, "{count} configuration item", "{count} configuration items"),
    toChange: t("Configuration items to change"),
    untilChecked: t("Nothing changes until you've seen which configuration items would be changed."),
    untilRun: t("Nothing changes until you've seen which configuration items it would be run on."),
  },
};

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
  family: SearchFamily;
  /** The ticked items. */
  selected: readonly string[];
  onClearSelection: () => void;
  onClose: () => void;
}

/**
 * Runs a command, or a one-off update, on the ticked items or on everything the search matches. The server first says which items that
 * is; only those are then changed, so what's confirmed is what's run even if the search matches more by then.
 */
export function BulkCommandPanel({ commands, update, preview, run, undo, family, selected, onClearSelection, onClose }: BulkCommandPanelProps) {
  const typeName = useTypeName();
  const { items, toChange, untilChecked, untilRun } = texts[family];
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
      title: t("Undo “{name}” on {items}?", { name, items: items(count) }),
      description: t("Each gets back the values it had before. Anything changed again since stays as it is, and so do notes."),
      action: t("Undo"),
      destructive: false,
    });
    if (confirmed) undo?.start(runId);
  }

  const targetInput = (
    <div className="grid gap-1.5">
      <Label htmlFor="bulkTarget">{update ? t("Change") : t("Run on")}</Label>
      <Select id="bulkTarget" value={target} onChange={(e) => setTarget(e.target.value as "selected" | "all")}>
        <option value="selected">{t("The selected ones ({count})", { count: selected.length })}</option>
        <option value="all">{t("Everything this search matches")}</option>
      </Select>
    </div>
  );
  const name = checked?.command.name ?? "";

  /** What a checked update or command will do, and to how many. */
  function plan({ items: found, total }: BulkPreview): string {
    if (found.length === 0) {
      return update ? t("The update can't be made on any of the {items}.", { items: items(total) }) : t("“{name}” can't be run on any of the {items}.", { name, items: items(total) });
    }
    const some = found.length < total ? t("{items} of {total}", { items: items(found.length), total }) : items(found.length);
    return update ? t("The update will be made on {items}.", { items: some }) : t("“{name}” will be run on {items}.", { name, items: some });
  }

  const wereSkipped = (count: number) => plural(count, "{items} was skipped.", "{items} were skipped.", { items: items(count) });

  return (
    <section aria-label={update ? t("Bulk update") : t("Run a command")} className="grid gap-3 rounded-lg border bg-background p-4 text-sm shadow-sm">
      {undo?.data ? (
        <>
          <p role="status">
            {undo.data.applied === 0 ? t("Nothing was put back.") : plural(undo.data.applied, "{items} was put back.", "{items} were put back.", { items: items(undo.data.applied) })}
            {undo.data.skipped > 0 && ` ${wereSkipped(undo.data.skipped)}`}
          </p>
          <ResultReasons label={t("Left as they are")} items={undo.data.items.filter((i) => i.reason)} />
          <div className="flex gap-2">
            <Button size="sm" onClick={onClose}>
              {t("Done|button")}
            </Button>
            <Button size="sm" variant="outline" onClick={back}>
              {t("Back")}
            </Button>
          </div>
        </>
      ) : run.data && checked ? (
        <>
          <p role="status">
            {update ? t("The update was applied to {items}.", { items: items(run.data.applied) }) : t("“{name}” was applied to {items}.", { name, items: items(run.data.applied) })}
            {run.data.skipped > 0 && ` ${wereSkipped(run.data.skipped)}`}
          </p>
          {run.data.skipped > 0 && (
            <ResultReasons label={t("Skipped")} items={run.data.items.filter((i) => i.outcome === "Skipped")} />
          )}
          <div className="flex gap-2">
            <Button size="sm" onClick={onClose}>
              {t("Done|button")}
            </Button>
            <Button size="sm" variant="outline" onClick={back}>
              {update ? t("Update again") : t("Run another")}
            </Button>
            {undo && undoable && (
              <Button size="sm" variant="outline" disabled={undo.isPending} onClick={() => void startUndo(undoable.runId, checked.command.name, undoable.applied)}>
                {undo.isPending ? t("Undoing…") : t("Undo")}
              </Button>
            )}
          </div>
        </>
      ) : checked && preview.data ? (
        <form
          aria-label={t("Run {name}", { name })}
          className="grid gap-3"
          onSubmit={(e) => {
            e.preventDefault();
            confirm();
          }}
        >
          <div className="grid gap-1">
            <p role="status" className="font-medium">
              {plan(preview.data)}
            </p>
            {Object.keys(checked.command.patch).length > 0 && (
              <p>
                {rich("Sets {fields}", { fields: <PatchSummary typeKey={checked.command.typeKey} patch={checked.command.patch} /> })}
              </p>
            )}
            {update && checked.note.trim() !== "" && preview.data.items.length > 0 && (
              <div className="grid gap-1">
                <p className={checked.command.noteVisibility === "Public" ? "font-medium" : undefined}>
                  {checked.command.noteVisibility === "Public" ? t("Adds a public note, which the requester sees:") : t("Adds an internal note:")}
                </p>
                <blockquote tabIndex={0} aria-label={t("Note to add")} className="max-h-40 overflow-y-auto border-l-2 pl-3 break-words whitespace-pre-wrap">
                  {checked.note.trim()}
                </blockquote>
              </div>
            )}
            {preview.data.otherType > 0 && <p className="text-muted-foreground">{t(update ? "Left out: {items} of another type." : "Left out: {items} of a type this command isn't for.", { items: items(preview.data.otherType) })}</p>}
            {preview.data.notAllowed > 0 && <p className="text-muted-foreground">{t("Left out: {items} you can't change.", { items: items(preview.data.notAllowed) })}</p>}
            {preview.data.warning && <p>{preview.data.warning}</p>}
          </div>
          {preview.data.items.length > 0 && (
            <>
              <p className="text-xs text-muted-foreground">{t("Any that refuse it, because of their status or a rule for example, are skipped and listed afterwards.")}</p>
              <ul aria-label={toChange} tabIndex={0} className="grid max-h-48 gap-1 overflow-y-auto rounded-md border p-2">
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
                {run.isPending ? (update ? t("Updating…") : t("Running…")) : t(update ? "Update {items}" : "Run on {items}", { items: items(preview.data.items.length) })}
              </Button>
            )}
            <Button type="button" size="sm" variant="outline" disabled={run.isPending} onClick={back}>
              {t("Back")}
            </Button>
          </div>
        </form>
      ) : update ? null : (
        <form
          aria-label={t("Choose a command")}
          className="flex flex-wrap items-end gap-3"
          onSubmit={(e) => {
            e.preventDefault();
            check(command);
          }}
        >
          <div className="grid gap-1.5">
            <Label htmlFor="bulkCommand">{t("Command")}</Label>
            <Select id="bulkCommand" value={key} required onChange={(e) => setKey(e.target.value)}>
              <option value="">{t("Choose…")}</option>
              {commands?.map((c) => (
                <option key={c.key} value={c.key}>
                  {typeName(c.typeKey)}: {c.name}
                </option>
              ))}
            </Select>
          </div>
          {targetInput}
          <Button type="submit" disabled={preview.isPending || !command || (target === "selected" && selected.length === 0)}>
            {preview.isPending ? t("Checking…") : t("Check")}
          </Button>
          <Button type="button" variant="ghost" onClick={onClose}>
            {t("Cancel")}
          </Button>
          <p className="basis-full text-xs text-muted-foreground">{untilRun}</p>
        </form>
      )}
      {update && (
        // Kept while the check is shown, so going back finds what was filled in.
        <div className={checked || undo?.data ? "hidden" : undefined}>
          <BulkUpdateForm {...update} untilChecked={untilChecked} checking={preview.isPending} disabled={target === "selected" && selected.length === 0} target={targetInput} onCheck={check} onCancel={onClose} />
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
          {i.label}: {i.reason && refusal(i.reason)}
        </li>
      ))}
    </ul>
  );
}
