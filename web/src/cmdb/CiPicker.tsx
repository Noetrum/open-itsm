import { useState } from "react";
import { useConfigurationItems, type ConfigurationItemSummary } from "@/api/queries";
import { Button } from "@/components/ui/button";
import { listError } from "@/search/searchText";
import { SearchBox } from "@/workItems/SearchBox";
import { ErrorMessage } from "@/components/ui/states";
import { t } from "@/i18n/i18n";

/** Finds a configuration item by name. Retired items and `exclude` aren't offered. */
export function CiPicker({ id, onPick, exclude = [], busy = false }: { id: string; onPick: (item: ConfigurationItemSummary) => void; exclude?: readonly string[]; busy?: boolean }) {
  const [q, setQ] = useState("");
  const found = useConfigurationItems({ q }, { enabled: q !== "" });
  const items = (found.data?.pages.flatMap((p) => p.items) ?? []).filter((i) => i.status !== "Retired" && !exclude.includes(i.id)).slice(0, 10);

  return (
    <div className="grid gap-2">
      <SearchBox id={id} label={t("Find an item")} onSearch={setQ} placeholder={t("Name or description")} />
      {q !== "" &&
        (found.isError ? (
          <ErrorMessage onRetry={() => void found.refetch()}>{listError(found.error)}</ErrorMessage>
        ) : found.isPending ? (
          <p className="text-sm text-muted-foreground">{t("Searching…")}</p>
        ) : items.length === 0 ? (
          <p className="text-sm text-muted-foreground">{t("No matching items.")}</p>
        ) : (
          <ul className="grid gap-1">
            {items.map((item) => (
              <li key={item.id} className="flex items-center justify-between gap-2 text-sm">
                <span>
                  {item.name} <span className="text-xs text-muted-foreground">({item.typeKey})</span>
                </span>
                <Button size="sm" variant="outline" disabled={busy} onClick={() => onPick(item)}>
                  {t("Select")}
                </Button>
              </li>
            ))}
          </ul>
        ))}
    </div>
  );
}
