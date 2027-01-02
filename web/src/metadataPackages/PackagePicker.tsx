import { useMemo } from "react";
import type { ConfigurationPackage } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { sectionLabels, wholeSectionLabels, type Section } from "./packageModel";
import { entriesOf, missingUses, type PackageEntry } from "./packageSelection";
import { shipped, t } from "@/i18n/i18n";

interface PackagePickerProps {
  pkg: ConfigurationPackage;
  chosen: ReadonlySet<string>;
  onChange: (chosen: ReadonlySet<string>) => void;
  /** Says what becomes of entries that are used but not chosen. */
  missingNote: string;
  disabled?: boolean;
}

const capitalized = (label: string) => label.charAt(0).toUpperCase() + label.slice(1);

/** Chooses which of a package's entries to include, by section. */
export function PackagePicker({ pkg, chosen, onChange, missingNote, disabled = false }: PackagePickerProps) {
  const entries = useMemo(() => entriesOf(pkg), [pkg]);
  const missing = useMemo(() => missingUses(pkg, chosen), [pkg, chosen]);
  const groups = (Object.keys(sectionLabels) as Section[])
    .map((section) => ({ section, label: capitalized(sectionLabels[section]), items: entries.filter((entry) => entry.section === section) }))
    .filter((group) => group.items.length > 0);

  const set = (items: readonly PackageEntry[], include: boolean) => {
    const next = new Set(chosen);
    for (const { id } of items) {
      if (include) next.add(id);
      else next.delete(id);
    }
    onChange(next);
  };

  if (entries.length === 0) return null;
  return (
    <fieldset className="grid gap-2" disabled={disabled}>
      <legend className="sr-only">{t("What to include")}</legend>
      <div className="flex flex-wrap items-center gap-3 text-sm">
        <span role="status">
          {t("{n} of {total} selected", { n: entries.filter((entry) => chosen.has(entry.id)).length, total: entries.length })}
        </span>
        <Button type="button" variant="outline" size="sm" onClick={() => set(entries, true)}>
          {t("Select all")}
        </Button>
        <Button type="button" variant="outline" size="sm" onClick={() => set(entries, false)}>
          {t("Select none")}
        </Button>
      </div>
      <ul className="divide-y rounded-md border">
        {groups.map(({ section, label, items }) => {
          const count = items.filter((entry) => chosen.has(entry.id)).length;
          return (
            <li key={section} className="flex items-start gap-2 px-3 py-2 text-sm">
              <input
                type="checkbox"
                className="mt-0.5"
                aria-label={wholeSectionLabels[section]}
                checked={count === items.length}
                ref={(box) => {
                  if (box) box.indeterminate = count > 0 && count < items.length;
                }}
                onChange={(e) => set(items, e.target.checked)}
              />
              <details className="min-w-0 flex-1">
                <summary className="cursor-pointer">
                  {label}{" "}
                  <span className="text-muted-foreground">
                    {t("({n} of {total})", { n: count, total: items.length })}
                  </span>
                </summary>
                <ul className="grid gap-1 py-2 sm:grid-cols-2">
                  {items.map((entry) => (
                    <li key={entry.id} className="min-w-0">
                      <label className="flex items-start gap-2">
                        <input type="checkbox" className="mt-0.5" checked={chosen.has(entry.id)} onChange={(e) => set([entry], e.target.checked)} />
                        <span className="min-w-0 break-words">
                          {shipped(entry.name)}
                          {entry.name !== entry.key && <code className="block text-xs break-all text-muted-foreground">{entry.key}</code>}
                        </span>
                      </label>
                    </li>
                  ))}
                </ul>
              </details>
            </li>
          );
        })}
      </ul>
      {missing.length > 0 && (
        <div role="status" className="grid justify-items-start gap-2 rounded-md border px-3 py-2 text-sm">
          <p>
            {t("What you selected also uses {names}.", { names: missing.map((entry) => shipped(entry.name)).join(", ") })} {missingNote}
          </p>
          <Button type="button" variant="outline" size="sm" onClick={() => set(missing, true)}>
            {t("Select these too")}
          </Button>
        </div>
      )}
    </fieldset>
  );
}
