import { Link } from "@tanstack/react-router";
import { createColumnHelper, flexRender, getCoreRowModel, useReactTable } from "@tanstack/react-table";
import type { WorkItem } from "@/api/client";
import { PriorityBadge, StatusBadge } from "@/workItems/WorkItemBadges";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";

const column = createColumnHelper<WorkItem>();
const dateFormat = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "short" });

const columns = [
  column.accessor("number", {
    header: "Number",
    cell: (info) => (
      <Link to="/work-items/$id" params={{ id: info.row.original.id }} className="font-mono text-primary underline-offset-4 hover:underline">
        {info.getValue()}
      </Link>
    ),
  }),
  column.accessor("title", { header: "Title" }),
  column.accessor("typeKey", { header: "Type" }),
  column.accessor("statusLabel", { header: "Status", cell: (info) => <StatusBadge label={info.getValue()} stateCategory={info.row.original.stateCategory} /> }),
  column.accessor("priority", { header: "Priority", cell: (info) => <PriorityBadge priority={info.getValue()} /> }),
  column.accessor((item) => item.assignmentGroup?.name ?? "—", { id: "group", header: "Group" }),
  column.accessor((item) => item.assignee?.displayName ?? "—", { id: "assignee", header: "Assignee" }),
  column.accessor("updatedAt", { header: "Updated", cell: (info) => dateFormat.format(new Date(info.getValue())) }),
];

export function WorkItemsTable({ items }: { items: WorkItem[] }) {
  // The React Compiler isn't enabled, so this hook's non-memoizable return value is fine here.
  // eslint-disable-next-line react-hooks/incompatible-library
  const table = useReactTable({ data: items, columns, getCoreRowModel: getCoreRowModel(), getRowId: (item) => item.id });

  return (
    <Table>
      <TableHeader>
        {table.getHeaderGroups().map((group) => (
          <TableRow key={group.id}>
            {group.headers.map((header) => (
              <TableHead key={header.id}>{flexRender(header.column.columnDef.header, header.getContext())}</TableHead>
            ))}
          </TableRow>
        ))}
      </TableHeader>
      <TableBody>
        {table.getRowModel().rows.length === 0 ? (
          <TableRow>
            <TableCell colSpan={columns.length} className="py-8 text-center text-muted-foreground">
              No work items.
            </TableCell>
          </TableRow>
        ) : (
          table.getRowModel().rows.map((row) => (
            <TableRow key={row.id}>
              {row.getVisibleCells().map((cell) => (
                <TableCell key={cell.id}>{flexRender(cell.column.columnDef.cell, cell.getContext())}</TableCell>
              ))}
            </TableRow>
          ))
        )}
      </TableBody>
    </Table>
  );
}
