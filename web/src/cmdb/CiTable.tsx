import { Link } from "@tanstack/react-router";
import { useTypesByKey, type ConfigurationItemListItem } from "@/api/queries";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { CiStatusBadge } from "./CiStatusBadge";
import { Clamped, FieldCell } from "@/listColumns/FieldCell";
import { ciColumns, columnLabel, fieldColumns, isBuiltIn } from "@/listColumns/listColumns";
import { useTypeName } from "@/workItems/useTypeNames";
import { locale, t } from "@/i18n/i18n";

const dateFormat = new Intl.DateTimeFormat(locale(), { dateStyle: "medium" });

const showDate = (iso: string | null) => (iso ? dateFormat.format(new Date(iso)) : "—");

const builtInCells: Readonly<Record<string, (item: ConfigurationItemListItem, typeName: (key: string) => string) => React.ReactNode>> = {
  name: (item) => (
    <Link to="/cmdb/$id" params={{ id: item.id }} className="font-medium text-primary underline-offset-4 hover:underline">
      {item.name}
    </Link>
  ),
  typeKey: (item, typeName) => typeName(item.typeKey),
  status: (item) => <CiStatusBadge status={item.status} />,
  updatedAt: (item) => showDate(item.updatedAt),
  lastSeenAt: (item) => showDate(item.lastSeenAt),
  ownerGroupId: (item) => item.ownerGroup?.name ?? "—",
  description: (item) => <Clamped>{item.description ?? "—"}</Clamped>,
  createdAt: (item) => showDate(item.createdAt),
  externalSource: (item) => item.externalSource ?? "—",
  externalId: (item) => <Clamped>{item.externalId ?? "—"}</Clamped>,
  missingSince: (item) => showDate(item.missingSince),
};

interface CiTableProps {
  items: readonly ConfigurationItemListItem[];
  /** Field paths in order; the default columns when left out. */
  columns?: readonly string[];
  /** Adds a tick box to each row. */
  selection?: { ids: ReadonlySet<string>; onChange: (ids: ReadonlySet<string>) => void };
}

export function CiTable({ items, columns = ciColumns.defaults, selection }: CiTableProps) {
  const typeName = useTypeName();
  // Only fields that come with a type need its definition.
  const types = useTypesByKey(columns.every((key) => isBuiltIn(ciColumns, key)) ? [] : items.map((item) => item.typeKey));
  const known = [...ciColumns.builtIn, ...fieldColumns(types)];
  const ticked = selection ? items.filter((item) => selection.ids.has(item.id)).length : 0;
  const toggle = (id: string) => {
    const ids = new Set(selection?.ids);
    if (!ids.delete(id)) ids.add(id);
    selection?.onChange(ids);
  };
  return (
    <Table>
      <TableHeader>
        <TableRow>
          {selection && (
            <TableHead className="w-8">
              <input
                type="checkbox"
                aria-label={t("Select every configuration item shown")}
                checked={ticked === items.length}
                ref={(box) => {
                  if (box) box.indeterminate = ticked > 0 && ticked < items.length;
                }}
                onChange={(e) => selection.onChange(new Set(e.target.checked ? items.map((item) => item.id) : []))}
              />
            </TableHead>
          )}
          {columns.map((key) => (
            <TableHead key={key}>{columnLabel(key, known)}</TableHead>
          ))}
        </TableRow>
      </TableHeader>
      <TableBody>
        {items.map((item) => (
          <TableRow key={item.id}>
            {selection && (
              <TableCell>
                <input type="checkbox" aria-label={t("Select {name}", { name: item.name })} checked={selection.ids.has(item.id)} onChange={() => toggle(item.id)} />
              </TableCell>
            )}
            {columns.map((key) => (
              <TableCell key={key}>
                {Object.hasOwn(builtInCells, key) ? builtInCells[key](item, typeName) : <FieldCell path={key} type={types.find((type) => type.key === item.typeKey)} ext={item.ext} />}
              </TableCell>
            ))}
          </TableRow>
        ))}
      </TableBody>
    </Table>
  );
}
