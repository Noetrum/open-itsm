import type { TimelineEntry } from "@/api/queries";
import { displayValue, fieldLabel } from "./timelineText";

const dateFormat = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "short" });

function Change({ change, extLabels }: { change: TimelineEntry["changes"][number]; extLabels: Record<string, string> }) {
  return (
    <li className="text-sm">
      <span className="font-medium">{fieldLabel(change.field, extLabels)}</span>
      {": "}
      <span className="text-muted-foreground line-through decoration-1">{displayValue(change.old, change.oldDisplay)}</span>
      {" → "}
      <span>{displayValue(change.new, change.newDisplay)}</span>
      {change.ruleKey && <span className="ml-2 text-xs text-muted-foreground">(rule {change.ruleKey})</span>}
    </li>
  );
}

function Entry({ entry, extLabels }: { entry: TimelineEntry; extLabels: Record<string, string> }) {
  const when = <time dateTime={entry.occurredAt}>{dateFormat.format(new Date(entry.occurredAt))}</time>;
  const who = <span className="font-medium">{entry.actor.displayName}</span>;

  if (entry.kind === "Note" && entry.note) {
    const internal = entry.note.visibility !== "Public";
    return (
      <li className={internal ? "rounded-md border border-amber-300 bg-amber-50 p-3" : "rounded-md border border-border p-3"}>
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
            <Change key={change.field} change={change} extLabels={extLabels} />
          ))}
        </ul>
      )}
    </li>
  );
}

export function Timeline({ entries, extLabels }: { entries: TimelineEntry[]; extLabels: Record<string, string> }) {
  if (entries.length === 0) return <p className="text-sm text-muted-foreground">Nothing has happened yet.</p>;
  return (
    <ol aria-label="Timeline" className="grid gap-3">
      {entries
        .filter((entry) => entry.kind === "Note" || entry.kind === "Created" || entry.kind === "Changed")
        .map((entry) => (
          <Entry key={entry.id} entry={entry} extLabels={extLabels} />
        ))}
    </ol>
  );
}
