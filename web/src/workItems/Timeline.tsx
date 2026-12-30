import { CirclePlus, Lock, MessageSquare, Pencil, type LucideIcon } from "lucide-react";
import type { TimelineEntry } from "@/api/queries";
import { RelativeTime } from "@/lib/RelativeTime";
import { cn } from "@/lib/utils";
import { displayItil, type CoreField } from "./itilModel";
import { displayValue, fieldLabel, isEmptyValue } from "./timelineText";

const dateFormat = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "short" });

interface Labels {
  extLabels: Record<string, string>;
  /** The type's built-in ITIL fields, so their changes read with labels rather than keys. */
  coreFields: readonly CoreField[];
}

type Change = TimelineEntry["changes"][number];

function showValue(core: CoreField | undefined, value: unknown, display: string | null): string {
  if (!core || display !== null) return displayValue(value, display);
  return displayItil(core, value, (iso) => dateFormat.format(new Date(iso))) ?? "—";
}

/** Said by the entry itself (who and when), or by the page above it. */
const saidElsewhere = new Set(["createdAt", "createdById", "typeKey", "coreTypeKey", "stateCategory", "title", "description"]);

/** What a new item started with: only what was filled in, out of the way until asked for. */
function StartingValues({ changes, extLabels, coreFields }: { changes: readonly Change[] } & Labels) {
  const filled = changes.filter((c) => !isEmptyValue(c.new) && !saidElsewhere.has(c.field));
  if (filled.length === 0) return null;
  return (
    <details className="mt-1 border-l border-border pl-3 text-sm">
      <summary className="cursor-pointer text-muted-foreground">Starting values</summary>
      <dl className="mt-1 grid gap-0.5">
        {filled.map((change) => {
          const core = coreFields.find((f) => f.path === change.field);
          return (
            <div key={change.field} className="flex flex-wrap gap-x-1">
              <dt className="font-medium">{core?.label ?? fieldLabel(change.field, extLabels)}:</dt>
              <dd className="break-words whitespace-pre-wrap">{showValue(core, change.new, change.newDisplay)}</dd>
            </div>
          );
        })}
      </dl>
    </details>
  );
}

function ChangeLine({ change, extLabels, coreFields }: { change: Change } & Labels) {
  const core = coreFields.find((f) => f.path === change.field);
  return (
    <li className="text-sm">
      <span className="font-medium">{core?.label ?? fieldLabel(change.field, extLabels)}</span>
      {": "}
      <span className="text-muted-foreground line-through decoration-1">{showValue(core, change.old, change.oldDisplay)}</span>
      {" → "}
      <span>{showValue(core, change.new, change.newDisplay)}</span>
      {change.ruleKey && <span className="ml-2 text-xs text-muted-foreground">(rule {change.ruleKey})</span>}
    </li>
  );
}

/** The entry's mark on the line that runs down the timeline. */
function Marker({ icon: Icon, className }: { icon: LucideIcon; className?: string }) {
  return (
    <span aria-hidden="true" className={cn("absolute top-1 left-0 grid size-7 place-items-center rounded-full border bg-background text-muted-foreground", className)}>
      <Icon className="size-3.5" />
    </span>
  );
}

function Entry({ entry, extLabels, coreFields }: { entry: TimelineEntry } & Labels) {
  const when = <RelativeTime iso={entry.occurredAt} />;
  const who = <span className="font-medium">{entry.actor.displayName}</span>;

  if (entry.kind === "Note" && entry.note) {
    const internal = entry.note.visibility !== "Public";
    return (
      <li className="relative pl-10">
        <Marker icon={internal ? Lock : MessageSquare} className={internal ? "border-amber-300 bg-amber-50 text-amber-800 dark:border-amber-700/60 dark:bg-amber-950 dark:text-amber-200" : "border-primary/40 text-primary"} />
        <div className={internal ? "rounded-md border border-amber-300 bg-amber-50 p-3 dark:border-amber-700/60 dark:bg-amber-950/40" : "rounded-md border border-border bg-background p-3 shadow-xs"}>
        <div className="mb-1 flex flex-wrap items-center gap-2 text-sm">
          {who}
          <span className="text-muted-foreground">{internal ? "added an internal note" : "replied"}</span>
          <span className="ml-auto text-xs text-muted-foreground">{when}</span>
        </div>
        {/* Rendered as text: note bodies are never interpreted as HTML or markdown. */}
        <p className="text-sm break-words whitespace-pre-wrap">{entry.note.body}</p>
        </div>
      </li>
    );
  }

  return (
    <li className="relative py-1.5 pl-10">
      <Marker icon={entry.kind === "Created" ? CirclePlus : Pencil} />
      <div className="flex flex-wrap items-center gap-2 text-sm">
        {who}
        <span className="text-muted-foreground">{entry.kind === "Created" ? "created this" : "changed"}</span>
        <span className="ml-auto text-xs text-muted-foreground">{when}</span>
      </div>
      {entry.kind === "Created" ? (
        <StartingValues changes={entry.changes} extLabels={extLabels} coreFields={coreFields} />
      ) : entry.changes.length > 0 && (
        <ul className="mt-1 grid gap-0.5 border-l border-border pl-3">
          {entry.changes.map((change) => (
            <ChangeLine key={change.field} change={change} extLabels={extLabels} coreFields={coreFields} />
          ))}
        </ul>
      )}
    </li>
  );
}

export function Timeline({ entries, extLabels, coreFields = [] }: { entries: TimelineEntry[]; extLabels: Record<string, string>; coreFields?: readonly CoreField[] }) {
  if (entries.length === 0) return <p className="text-sm text-muted-foreground">Nothing has happened yet.</p>;
  return (
    <ol aria-label="Timeline" className="relative grid gap-4 before:absolute before:top-2 before:bottom-2 before:left-3.5 before:w-px before:bg-border">
      {entries
        .filter((entry) => entry.kind === "Note" || entry.kind === "Created" || entry.kind === "Changed")
        .map((entry) => (
          <Entry key={entry.id} entry={entry} extLabels={extLabels} coreFields={coreFields} />
        ))}
    </ol>
  );
}
