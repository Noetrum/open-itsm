import { Link } from "@tanstack/react-router";
import { Card } from "@/components/ui/card";
import type { CatalogSection } from "./portalModel";

/** The kinds of request someone can raise, grouped as "Report an issue" and "Request something". */
export function Catalog({ sections }: { sections: readonly CatalogSection[] }) {
  if (sections.length === 0) return <p className="text-muted-foreground">There is nothing you can request here yet.</p>;
  return (
    <div className="grid gap-4 sm:grid-cols-2">
      {sections.map((section) => (
        <Card key={section.title} className="grid content-start gap-3">
          <div>
            <h2 className="font-semibold">{section.title}</h2>
            <p className="text-sm text-muted-foreground">{section.description}</p>
          </div>
          <ul className="grid gap-1">
            {section.types.map((type) => (
              <li key={type.key}>
                <Link to="/portal/new" search={{ type: type.key }} className="text-sm underline-offset-4 hover:underline">
                  {type.name}
                </Link>
                {type.description && <span className="text-sm text-muted-foreground"> — {type.description}</span>}
              </li>
            ))}
          </ul>
        </Card>
      ))}
    </div>
  );
}
