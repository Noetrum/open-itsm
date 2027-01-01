import { ciStatusName } from "./fieldCatalog";
import { CirclePlus, Lock, MessageSquare, Pencil, type LucideIcon } from "lucide-react";
import type { TimelineEntry } from "@/api/queries";
import { ExtensionValue } from "@/forms/ExtensionValue";
import { extensionDisplay } from "@/forms/extensionDisplay";
import type { Field } from "@/forms/formRules";
import { RelativeTime } from "@/lib/RelativeTime";
import { cn } from "@/lib/utils";
import { displayItil, type CoreField } from "./itilModel";
import { displayValue, fieldLabel, isEmptyValue } from "./timelineText";
import { locale, shipped, t } from "@/i18n/i18n";

const dateFormat = new Intl.DateTimeFormat(locale(), { dateStyle: "medium", timeStyle: "short" });

interface Labels {
  /** The type's admin-defined fields, so their changes read with labels and people's names. */
  fields: readonly Field[];
  /** The type's built-in ITIL fields, so their changes read with labels rather than keys. */
  coreFields: readonly CoreField[];
}

type Change = TimelineEntry["changes"][number];

const extensionField = (path: string, fields: readonly Field[]) => fields.find((f) => path === `ext.${f.key}`);

const labelOf = (path: string, core: CoreField | undefined, fields: readonly Field[]) => (core && shipped(core.label)) ?? shipped(extensionField(path, fields)?.label ?? fieldLabel(path, {}));

function ChangedValue({ path, value, display, core, fields }: { path: string; value: unknown; display: string | null; core: CoreField | undefined; fields: readonly Field[] }) {
  if (display !== null) return <>{path === "status" ? shipped(display) : display}</>;
  if (core) return <>{displayItil(core, value, (iso) => dateFormat.format(new Date(iso))) ?? "—"}</>;
  // Only configuration items have statuses the server sends no name for.
  if (path === "status" && typeof value === "string") return <>{ciStatusName(value)}</>;
  const field = extensionField(path, fields);
  const [shown] = field ? extensionDisplay([field], { [field.key]: value }) : [];
  return shown ? <ExtensionValue value={shown} /> : <>{displayValue(value, null)}</>;
}

/** Said by the entry itself (who and when), or by the page above it. */
const saidElsewhere = new Set(["createdAt", "createdById", "typeKey", "coreTypeKey", "stateCategory", "title", "name", "description"]);

/** What a new item started with: only what was filled in, out of the way until asked for. */
function StartingValues({ changes, fields, coreFields }: { changes: readonly Change[] } & Labels) {
  const filled = changes.filter((c) => !isEmptyValue(c.new) && !saidElsewhere.has(c.field));
  if (filled.length === 0) return null;
  return (
    <details className="mt-1 border-l border-border pl-3 text-sm">
      <summary className="cursor-pointer text-muted-foreground">{t("Starting values")}</summary>
      <dl className="mt-1 grid gap-0.5">
        {filled.map((change) => {
          const core = coreFields.find((f) => f.path === change.field);
          return (
            <div key={change.field} className="flex flex-wrap gap-x-1">
              <dt className="font-medium">{labelOf(change.field, core, fields)}:</dt>
              <dd className="break-words whitespace-pre-wrap"><ChangedValue path={change.field} value={change.new} display={change.newDisplay} core={core} fields={fields} /></dd>
            </div>
          );
        })}
      </dl>
    </details>
  );
}

function ChangeLine({ change, fields, coreFields }: { change: Change } & Labels) {
  const core = coreFields.find((f) => f.path === change.field);
  return (
    <li className="text-sm">
      <span className="font-medium">{labelOf(change.field, core, fields)}</span>
      {": "}
      <span className="text-muted-foreground line-through decoration-1"><ChangedValue path={change.field} value={change.old} display={change.oldDisplay} core={core} fields={fields} /></span>
      {" → "}
      <span><ChangedValue path={change.field} value={change.new} display={change.newDisplay} core={core} fields={fields} /></span>
      {change.ruleKey && <span className="ml-2 text-xs text-muted-foreground">({change.ruleKey === "automatic-assignment" ? t("assigned automatically") : t("rule {name}", { name: change.ruleKey })})</span>}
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

function Entry({ entry, fields, coreFields }: { entry: TimelineEntry } & Labels) {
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
          <span className="text-muted-foreground">{internal ? t("added an internal note") : entry.note.chatId ? t("said in a live chat") : t("replied")}</span>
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
        <span className="text-muted-foreground">{entry.kind === "Created" ? t("created this") : t("changed")}</span>
        <span className="ml-auto text-xs text-muted-foreground">{when}</span>
      </div>
      {entry.kind === "Created" ? (
        <StartingValues changes={entry.changes} fields={fields} coreFields={coreFields} />
      ) : entry.changes.length > 0 && (
        <ul className="mt-1 grid gap-0.5 border-l border-border pl-3">
          {entry.changes.map((change) => (
            <ChangeLine key={change.field} change={change} fields={fields} coreFields={coreFields} />
          ))}
        </ul>
      )}
    </li>
  );
}

export function Timeline({ entries, fields, coreFields = [], empty = t("Nothing has happened yet.") }: { entries: TimelineEntry[]; fields: readonly Field[]; coreFields?: readonly CoreField[]; empty?: string }) {
  if (entries.length === 0) return <p className="text-sm text-muted-foreground">{empty}</p>;
  return (
    <ol aria-label={t("Timeline")} className="relative grid gap-4 before:absolute before:top-2 before:bottom-2 before:left-3.5 before:w-px before:bg-border">
      {entries
        .filter((entry) => entry.kind === "Note" || entry.kind === "Created" || entry.kind === "Changed")
        .map((entry) => (
          <Entry key={entry.id} entry={entry} fields={fields} coreFields={coreFields} />
        ))}
    </ol>
  );
}
