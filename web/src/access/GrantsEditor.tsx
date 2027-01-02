import type { PermissionInfo } from "@/api/integrations";
import { Badge } from "@/components/ui/badge";
import { scopeNames, scopes, toggle, type GrantSet } from "./accessModel";
import { shipped, t } from "@/i18n/i18n";

/** Checkboxes for each permission, and for scoped ones each scope it may be held at. */
export function GrantsEditor({ catalog, value, onChange, disabled = false }: { catalog: readonly PermissionInfo[]; value: GrantSet; onChange: (next: GrantSet) => void; disabled?: boolean }) {
  return (
    <fieldset className="grid gap-2" disabled={disabled}>
      <legend className="sr-only">{t("Grants")}</legend>
      {catalog.map((p) => (
        <div key={p.name} className="grid gap-1 border-b border-border pb-2 text-sm sm:grid-cols-[minmax(0,1fr)_auto]">
          <div>
            <code className="text-xs">{p.name}</code>
            {p.isPrivileged && (
              <Badge tone="danger" className="ml-1">
                {t("Privileged")}
              </Badge>
            )}
            <span className="block text-xs text-muted-foreground">{shipped(p.description)}</span>
          </div>
          {p.isScoped ? (
            <div className="flex flex-wrap gap-3">
              {scopes.map((s) => (
                <label key={s} className="flex items-center gap-1 text-xs">
                  <input
                    type="checkbox"
                    aria-label={`${p.name} ${scopeNames[s]}`}
                    checked={value.get(p.name)?.has(s) ?? false}
                    onChange={(e) => onChange(toggle(value, p.name, s, e.target.checked))}
                  />
                  {scopeNames[s]}
                </label>
              ))}
            </div>
          ) : (
            <label className="flex items-center gap-1 text-xs">
              <input type="checkbox" aria-label={p.name} checked={value.has(p.name)} onChange={(e) => onChange(toggle(value, p.name, null, e.target.checked))} />
              {t("Granted")}
            </label>
          )}
        </div>
      ))}
    </fieldset>
  );
}
