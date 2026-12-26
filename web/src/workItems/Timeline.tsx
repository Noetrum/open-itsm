import type { TimelineEntry } from "@/api/queries";
import { displayItil, type CoreField } from "./itilModel";
import { displayValue, fieldLabel } from "./timelineText";

const dateFormat = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "short" });

interface Labels {
  extLabels: Record<string, string>;
  /** The type's built-in ITIL fields, so their changes read with labels rather than keys. */
  coreFields: readonly CoreField[];
}

function Change({ change, extLabels, coreFields }: { change: TimelineEntry["changes"][number] } & Labels) {
  const core = coreFields.find((f) => f.path === change.field);
  const show = (value: unknown, display: string | null) =>
    core && display === null ? (displayItil(core, value, (iso) => dateFormat.format(new Date(iso))) ?? "—") : displayValue(value, display);
  return (
    <li className="text-sm">
      <span className="font-medium">{core?.label ?? fieldLabel(change.field, extLabels)}</span>
      {": "}
      <span className="text-muted-foreground line-through decoration-1">{show(change.old, change.oldDisplay)}</span>
      {" → "}
      <span>{show(change.new, change.newDisplay)}</span>
      {change.ruleKey && <span className="ml-2 text-xs text-muted-foreground">(rule {change.ruleKey})</span>}
    </li>
  );
}

function Entry({ entry, extLabels, coreFields }: { entry: TimelineEntry } & Labels) {
  const when = <time dateTime={entry.occurredAt}>{dateFormat.format(new Date(entry.occurredAt))}</time>;
  const who = <span className="font-medium">{entry.actor.displayName}</span>;

  if (entry.kind === "Note" && entry.note) {
    const internal = entry.note.visibility !== "Public";
    return (
      <li className={internal ? "rounded-md border border-amber-300 bg-amber-50 p-3 dark:border-amber-700/60 dark:bg-amber-950/40" : "rounded-md border border-border bg-background p-3"}>
        <div className="mb-1 flex flex-wrap items-center gap-2 text-sm">
          {who}
          <span className="text-muted-foreground">{internal ? "added an internal note" : "replied"}</span>
          <span className="ml-auto text-xs text-muted-foreground">{when}</span>
        </div>
        {/* Rendered as text: note bodies are never interpreted as HTML or markdown. */}
        <p className="whitespace-pre-wrap text-sm">{entry.note.body}</p>
      </li>
    );
  }

  return (
    <li className="px-3 py-1">
      <div className="flex flex-wrap items-center gap-2 text-sm">
        {who}
        <span className="text-muted-foreground">{entry.kind === "Created" ? "created this" : "changed"}</span>
        <span className="ml-auto text-xs text-muted-foreground">{when}</span>
      </div>
      {entry.changes.length > 0 && (
        <ul className="mt-1 grid gap-0.5 border-l border-border pl-3">
          {entry.changes.map((change) => (
            <Change key={change.field} change={change} extLabels={extLabels} coreFields={coreFields} />
          ))}
        </ul>
      )}
    </li>
  );
}

export function Timeline({ entries, extLabels, coreFields = [] }: { entries: TimelineEntry[]; extLabels: Record<string, string>; coreFields?: readonly CoreField[] }) {
  if (entries.length === 0) return <p className="text-sm text-muted-foreground">Nothing has happened yet.</p>;
  return (
    <ol aria-label="Timeline" className="grid gap-3">
      {entries
        .filter((entry) => entry.kind === "Note" || entry.kind === "Created" || entry.kind === "Changed")
        .map((entry) => (
          <Entry key={entry.id} entry={entry} extLabels={extLabels} coreFields={coreFields} />
        ))}
    </ol>
  );
}
