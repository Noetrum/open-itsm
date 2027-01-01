import { ciStatusName } from "@/workItems/fieldCatalog";
import { useTypeName } from "@/workItems/useTypeNames";
import { Link } from "@tanstack/react-router";
import { useMemo, useState } from "react";
import type { Impact } from "@/api/queries";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { cn } from "@/lib/utils";
import { layOut, nodeSize, reasonsFor } from "./impactModel";
import { plural, t } from "@/i18n/i18n";

interface ImpactMapProps {
  label: string;
  map: Impact;
}

const away = (step: number) => (step === 0 ? t("Start|impact map") : plural(step, "{count} step", "{count} steps"));

function ImpactList({ map, typeName }: { map: Impact; typeName: (key: string) => string }) {
  return (
    <Table>
      <TableHeader>
        <TableRow>
          <TableHead>{t("Item")}</TableHead>
          <TableHead>{t("Type")}</TableHead>
          <TableHead>{t("Distance")}</TableHead>
          <TableHead>{t("Because it")}</TableHead>
        </TableRow>
      </TableHeader>
      <TableBody>
        {map.items.map((item) => (
          <TableRow key={item.id}>
            <TableCell>
              <Link to="/cmdb/$id" params={{ id: item.id }} className="font-medium text-primary underline-offset-4 hover:underline">
                {item.name}
              </Link>
              {item.status !== "Active" && <span className="text-xs text-muted-foreground"> ({ciStatusName(item.status)})</span>}
            </TableCell>
            <TableCell>{typeName(item.typeKey)}</TableCell>
            <TableCell>{away(item.step)}</TableCell>
            <TableCell>{reasonsFor(map, item).join(", ") || "—"}</TableCell>
          </TableRow>
        ))}
      </TableBody>
    </Table>
  );
}

/** Items in columns by how far they are from the start, with lines for the relationships. The list says the same in words. */
export function ImpactMap({ label, map }: ImpactMapProps) {
  const typeName = useTypeName();
  const [asList, setAsList] = useState(false);
  const [active, setActive] = useState<string | null>(null);
  const layout = useMemo(() => layOut(map), [map]);
  const touched = new Set(active === null ? [] : layout.links.filter((l) => l.from === active || l.to === active).flatMap((l) => [l.from, l.to]));
  const faded = (id: string) => active !== null && id !== active && !touched.has(id);

  return (
    <div className="grid gap-3">
      <button type="button" className="justify-self-end text-sm text-primary underline-offset-4 hover:underline" onClick={() => setAsList(!asList)}>
        {asList ? t("Show map") : t("Show list")}
      </button>
      {asList ? (
        <ImpactList map={map} typeName={typeName} />
      ) : (
        <div role="group" aria-label={label} tabIndex={0} className="max-h-[70vh] overflow-auto rounded-md p-2">
          <div className="relative" style={{ width: layout.width, height: layout.height }}>
            <svg aria-hidden="true" className="pointer-events-none absolute inset-0" width={layout.width} height={layout.height}>
              {layout.links.map((l) => {
                const on = active !== null && (l.from === active || l.to === active);
                return <path key={l.key} d={l.path} fill="none" strokeWidth={on ? 2 : 1.5} className={cn(on ? "stroke-primary" : "stroke-muted-foreground/60", active !== null && !on && "opacity-25")} />;
              })}
            </svg>
            {layout.items.map(({ item, x, y }) => (
              <Link
                key={item.id}
                to="/cmdb/$id"
                params={{ id: item.id }}
                title={item.name}
                className={cn(
                  "absolute flex flex-col justify-center rounded-md border bg-background px-3 text-sm outline-none hover:border-primary focus-visible:ring-2 focus-visible:ring-primary/60",
                  item.step === 0 && "border-2 border-primary",
                  faded(item.id) && "opacity-40",
                )}
                style={{ left: x, top: y, ...nodeSize }}
                onMouseEnter={() => setActive(item.id)}
                onMouseLeave={() => setActive(null)}
                onFocus={() => setActive(item.id)}
                onBlur={() => setActive(null)}
              >
                <span className="truncate font-medium">{item.name}</span>
                <span className="truncate text-xs text-muted-foreground">
                  {typeName(item.typeKey)}
                  {item.status !== "Active" && `, ${ciStatusName(item.status)}`}
                </span>
              </Link>
            ))}
          </div>
        </div>
      )}
    </div>
  );
}
