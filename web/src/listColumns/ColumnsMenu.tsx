import { ArrowDown, ArrowUp, Columns3, X } from "lucide-react";
import { useEffect, useId, useRef } from "react";
import { useTypesByKey } from "@/api/queries";
import { DisclosureMenu } from "@/components/DisclosureMenu";
import { Button } from "@/components/ui/button";
import { Select } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { ErrorMessage, Loading } from "@/components/ui/states";
import { columnLabel, fieldColumns, maxColumns, type ListColumnSet } from "./listColumns";
import { t } from "@/i18n/i18n";

interface ColumnsMenuProps {
  set: ListColumnSet;
  /** The columns shown now, in order. */
  columns: readonly string[];
  /** Whose fields can be added as columns. */
  typeKeys: readonly string[];
  /** Null goes back to the columns shown when none are chosen. */
  onChange: (columns: readonly string[] | null) => void;
  /** Where the choice is kept, when that's not the person's own settings. */
  note?: string;
  error?: string;
  /** Which fields are offered; by default, those of the types in the list. */
  hint?: string;
  resetLabel?: string;
}

interface SavedColumns {
  data: unknown;
  error: Error | null;
  refetch: () => unknown;
}

/**
 * Chooses which columns a list shows and in which order. Until the `saved` ones are there nothing can be changed, because a change
 * starts from the columns shown and would replace them.
 */
export function ColumnsMenu({ saved, ...props }: ColumnsMenuProps & { saved: SavedColumns }) {
  return (
    <DisclosureMenu
      label={
        <>
          <Columns3 aria-hidden="true" />
          {t("Columns")}
        </>
      }
      variant="outline"
      panelClassName="w-80 max-w-[calc(100vw-2rem)] p-3"
    >
      {saved.data ? <ColumnsPanel {...props} /> : saved.error ? <ErrorMessage onRetry={() => void saved.refetch()}>{saved.error.message}</ErrorMessage> : <Loading />}
    </DisclosureMenu>
  );
}

export function ColumnsPanel({
  set,
  columns,
  typeKeys,
  onChange,
  note,
  error,
  hint = t("Offers the fields of the types in the list. Filter by a type to see its own."),
  resetLabel = t("Reset columns"),
}: ColumnsMenuProps) {
  const id = useId();
  const offered = [...set.builtIn, ...fieldColumns(useTypesByKey(typeKeys))];
  const toAdd = offered.filter((c) => !columns.includes(c.key));
  const sections = [...new Set(toAdd.map((c) => c.section))];
  const panel = useRef<HTMLDivElement>(null);
  // A button that moved with its row, or went with it, loses the focus: put it back where the person was.
  const refocus = useRef<string | null>(null);
  useEffect(() => {
    if (refocus.current === null) return;
    panel.current?.querySelector<HTMLElement>(`[data-focus="${refocus.current}"]`)?.focus();
    refocus.current = null;
  }, [columns]);

  function move(index: number, by: -1 | 1) {
    const to = index + by;
    if (to < 0 || to >= columns.length) return;
    const next = [...columns];
    [next[index], next[to]] = [next[to], next[index]];
    refocus.current = `${by < 0 ? "up" : "down"} ${columns[index]}`;
    onChange(next);
  }

  function remove(key: string) {
    refocus.current = "add";
    onChange(columns.filter((c) => c !== key));
  }

  return (
    <div ref={panel} className="grid gap-3">
      <ol aria-label={t("Columns shown")} className="grid max-h-80 gap-0.5 overflow-y-auto">
        {columns.map((key, index) => {
          const label = columnLabel(key, offered);
          return (
            <li key={key} className="flex items-center gap-0.5 text-sm">
              <span className="min-w-0 flex-1 truncate">{label}</span>
              <Button size="sm" variant="ghost" data-focus={`up ${key}`} aria-label={t("Move {name} up", { name: label })} aria-disabled={index === 0} className="aria-disabled:opacity-40" onClick={() => move(index, -1)}>
                <ArrowUp aria-hidden="true" />
              </Button>
              <Button size="sm" variant="ghost" data-focus={`down ${key}`} aria-label={t("Move {name} down", { name: label })} aria-disabled={index === columns.length - 1} className="aria-disabled:opacity-40" onClick={() => move(index, 1)}>
                <ArrowDown aria-hidden="true" />
              </Button>
              <Button size="sm" variant="ghost" aria-label={t("Remove {name}|from a list", { name: label })} disabled={key === set.locked} onClick={() => remove(key)}>
                <X aria-hidden="true" />
              </Button>
            </li>
          );
        })}
      </ol>
      <div className="grid gap-1.5">
        <Label htmlFor={id}>{t("Add a column")}</Label>
        <Select id={id} data-focus="add" value="" disabled={columns.length >= maxColumns} onChange={(e) => e.target.value && onChange([...columns, e.target.value])}>
          <option value="">{columns.length >= maxColumns ? t("At most {max} columns", { max: maxColumns }) : t("Choose a field…")}</option>
          {sections.map((section) => (
            <optgroup key={section} label={section}>
              {toAdd
                .filter((c) => c.section === section)
                .map((c) => (
                  <option key={c.key} value={c.key}>
                    {c.label}
                  </option>
                ))}
            </optgroup>
          ))}
        </Select>
        <p className="text-xs text-muted-foreground">{hint}</p>
      </div>
      {note && <p className="text-xs text-muted-foreground">{note}</p>}
      {error && (
        <p role="alert" className="text-xs text-destructive">
          {error}
        </p>
      )}
      <Button variant="outline" size="sm" className="justify-self-start" onClick={() => onChange(null)}>
        {resetLabel}
      </Button>
    </div>
  );
}
