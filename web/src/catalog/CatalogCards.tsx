import { Link } from "@tanstack/react-router";
import { useMemo, useState } from "react";
import type { CatalogOffer } from "@/api/catalog";
import { Badge } from "@/components/ui/badge";
import { Input, Select } from "@/components/ui/input";
import { Label } from "@/components/ui/label";
import { groupOffers, iconFor } from "./catalogModel";
import { EmptyState } from "@/components/ui/states";
import { SearchX } from "lucide-react";
import { shipped, t } from "@/i18n/i18n";

/** The service catalog as cards, searchable and grouped by category. */
export function CatalogCards({ offers }: { offers: readonly CatalogOffer[] }) {
  const [search, setSearch] = useState("");
  const [category, setCategory] = useState("");
  const all = useMemo(() => groupOffers(offers), [offers]);
  const groups = groupOffers(offers, search, category);

  return (
    <div className="grid gap-4">
      <div className="flex flex-wrap items-end gap-3">
        <div className="grid min-w-64 flex-1 gap-1.5">
          <Label htmlFor="catalog-search">{t("Search the catalog")}</Label>
          <Input id="catalog-search" type="search" value={search} maxLength={100} placeholder={t("Laptop, access, software…")} onChange={(e) => setSearch(e.target.value)} />
        </div>
        {all.length > 1 && (
          <div className="grid gap-1.5">
            <Label htmlFor="catalog-category">{t("Category")}</Label>
            <Select id="catalog-category" value={category} onChange={(e) => setCategory(e.target.value)}>
              <option value="">{t("All")}</option>
              {all.map((g) => g.category !== null && (
                <option key={g.category} value={g.category}>
                  {shipped(g.label)}
                </option>
              ))}
            </Select>
          </div>
        )}
      </div>
      {groups.length === 0 && <EmptyState icon={SearchX}>{t("Nothing in the catalog matches.")}</EmptyState>}
      {groups.map((group) => (
        <section key={group.category ?? ""} className="grid gap-2" aria-label={shipped(group.label)}>
          <h3 className="text-sm font-medium text-muted-foreground">{shipped(group.label)}</h3>
          <ul className="grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
            {group.offers.map((offer) => (
              <li key={offer.key} className="relative flex gap-3 rounded-md border border-border bg-background p-4 shadow-sm transition-colors focus-within:border-primary hover:border-primary">
                <span aria-hidden="true" className="text-2xl leading-none">
                  {iconFor(offer.icon)}
                </span>
                <div className="grid content-start justify-items-start gap-1">
                  {/* The link covers the whole card. */}
                  <Link to="/portal/catalog/$key" params={{ key: offer.key }} className="font-medium after:absolute after:inset-0">
                    {offer.name}
                  </Link>
                  {offer.summary && <p className="text-sm text-muted-foreground">{offer.summary}</p>}
                  {offer.needsApproval && <Badge tone="info">{t("Needs approval")}</Badge>}
                </div>
              </li>
            ))}
          </ul>
        </section>
      ))}
    </div>
  );
}
