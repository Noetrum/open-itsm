import { Link } from "@tanstack/react-router";
import type { ConfigurationItemSummary } from "@/api/queries";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { useTypeName } from "@/workItems/useTypeNames";

const dateFormat = new Intl.DateTimeFormat(undefined, { dateStyle: "medium" });

interface CiTableProps {
  items: readonly ConfigurationItemSummary[];
  /** Adds a tick box to each row. */
  selection?: { ids: ReadonlySet<string>; onChange: (ids: ReadonlySet<string>) => void };
}

export function CiTable({ items, selection }: CiTableProps) {
  const typeName = useTypeName();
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
                aria-label="Select every configuration item shown"
                checked={ticked === items.length}
                ref={(box) => {
                  if (box) box.indeterminate = ticked > 0 && ticked < items.length;
                }}
                onChange={(e) => selection.onChange(new Set(e.target.checked ? items.map((item) => item.id) : []))}
              />
            </TableHead>
          )}
          <TableHead>Name</TableHead>
          <TableHead>Type</TableHead>
          <TableHead>Status</TableHead>
          <TableHead>Updated</TableHead>
          <TableHead>Last synced</TableHead>
        </TableRow>
      </TableHeader>
      <TableBody>
        {items.map((item) => (
          <TableRow key={item.id}>
            {selection && (
              <TableCell>
                <input type="checkbox" aria-label={`Select ${item.name}`} checked={selection.ids.has(item.id)} onChange={() => toggle(item.id)} />
              </TableCell>
            )}
            <TableCell>
              <Link to="/cmdb/$id" params={{ id: item.id }} className="font-medium underline-offset-4 hover:underline">
                {item.name}
              </Link>
            </TableCell>
            <TableCell>{typeName(item.typeKey)}</TableCell>
            <TableCell>{item.status}</TableCell>
            <TableCell>{dateFormat.format(new Date(item.updatedAt))}</TableCell>
            <TableCell>{item.lastSeenAt ? dateFormat.format(new Date(item.lastSeenAt)) : "—"}</TableCell>
          </TableRow>
        ))}
      </TableBody>
    </Table>
  );
}
