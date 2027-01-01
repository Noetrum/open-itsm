import { Link } from "@tanstack/react-router";
import { Card } from "@/components/ui/card";
import type { CatalogSection } from "./portalModel";
import { ChevronRight } from "lucide-react";
import { shipped, t } from "@/i18n/i18n";

/** The kinds of request someone can raise, grouped as "Report an issue" and "Request something". */
export function Catalog({ sections }: { sections: readonly CatalogSection[] }) {
  if (sections.length === 0) return <p className="text-muted-foreground">{t("There is nothing you can request here yet.")}</p>;
  return (
    <div className="grid gap-4 sm:grid-cols-2">
      {sections.map((section) => (
        <Card key={section.title} className="grid content-start gap-3">
          <div>
            <h2 className="font-semibold">{section.title}</h2>
            <p className="text-sm text-muted-foreground">{section.description}</p>
          </div>
          <ul className="grid gap-2">
            {section.types.map((type) => (
              <li key={type.key} className="relative rounded-md border border-border py-3 pr-10 pl-3 transition-colors focus-within:border-primary hover:border-primary">
                {/* The link covers the whole row. */}
                <Link to="/portal/new" search={{ type: type.key }} className="font-medium after:absolute after:inset-0">
                  {shipped(type.name)}
                </Link>
                <ChevronRight aria-hidden="true" className="absolute top-1/2 right-3 size-4 -translate-y-1/2 text-muted-foreground" />
                {type.description && <p className="text-sm text-muted-foreground">{type.description}</p>}
              </li>
            ))}
          </ul>
        </Card>
      ))}
    </div>
  );
}
