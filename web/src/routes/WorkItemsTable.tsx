import { createContext, useContext } from "react";
import { Link } from "@tanstack/react-router";
import { createColumnHelper, flexRender, getCoreRowModel, useReactTable } from "@tanstack/react-table";
import { ArrowDown, ArrowUp, ChevronsUpDown } from "lucide-react";
import type { WorkItem } from "@/api/client";
import { useWorkItemSlas, type ListedSlas } from "@/api/queries";
import { RelativeTime } from "@/lib/RelativeTime";
import { SlaBadge } from "@/sla/SlaTimers";
import { sortableFields, type SortField } from "@/workItems/listSearch";
import { useTypeName } from "@/workItems/useTypeNames";
import { PriorityBadge, StatusBadge } from "@/workItems/WorkItemBadges";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";

function TypeName({ typeKey }: { typeKey: string }) {
  return <>{useTypeName()(typeKey)}</>;
}

const ListedSlasContext = createContext<ListedSlas>({ byItem: new Map(), isPending: true, isError: false });

/** A dash means no SLA, so it only appears once that's known. */
function SlaCell({ id }: { id: string }) {
  const { byItem, isPending, isError } = useContext(ListedSlasContext);
  const sla = byItem.get(id);
  if (sla) return <SlaBadge sla={sla} />;
  if (isError) return <span className="text-muted-foreground">Unavailable</span>;
  return isPending ? null : <>—</>;
}

const column = createColumnHelper<WorkItem>();

const columns = [
  column.accessor("number", {
    header: "Number",
    cell: (info) => (
      <Link to="/work-items/$id" params={{ id: info.row.original.id }} className="font-mono whitespace-nowrap text-primary underline-offset-4 hover:underline">
        {info.getValue()}
      </Link>
    ),
  }),
  column.accessor("title", {
    header: "Title",
    cell: (info) => (
      // The number is the link people tab to and hear; this one is a bigger target for the mouse.
      <Link to="/work-items/$id" params={{ id: info.row.original.id }} tabIndex={-1} title={info.getValue()} className="line-clamp-2 min-w-48 font-medium break-words underline-offset-4 hover:underline">
        {info.getValue()}
      </Link>
    ),
  }),
  column.accessor("typeKey", { header: "Type", cell: (info) => <TypeName typeKey={info.getValue()} /> }),
  column.accessor("statusLabel", { header: "Status", cell: (info) => <StatusBadge label={info.getValue()} stateCategory={info.row.original.stateCategory} /> }),
  column.accessor("priority", { header: "Priority", cell: (info) => <PriorityBadge priority={info.getValue()} /> }),
  column.display({ id: "sla", header: "SLA", cell: (info) => <SlaCell id={info.row.id} /> }),
  column.accessor((item) => item.assignmentGroup?.name ?? "—", { id: "group", header: "Group" }),
  column.accessor((item) => item.assignee?.displayName ?? "—", { id: "assignee", header: "Assignee" }),
  column.accessor("updatedAt", { header: "Updated", cell: (info) => <RelativeTime iso={info.getValue()} /> }),
];

interface SortHeaderProps {
  field: SortField;
  label: string;
  sort: string | undefined;
  onSort: (field: SortField) => void;
}

function SortHeader({ field, label, sort, onSort }: SortHeaderProps) {
  const direction = sort === field ? "ascending" : sort === `-${field}` ? "descending" : undefined;
  const Icon = direction === "ascending" ? ArrowUp : direction === "descending" ? ArrowDown : ChevronsUpDown;
  return (
    <TableHead aria-sort={direction ?? "none"}>
      <button type="button" className="inline-flex cursor-pointer items-center gap-1 rounded uppercase hover:text-foreground focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-primary" onClick={() => onSort(field)}>
        {label}
        <Icon aria-hidden="true" className={direction ? "size-3.5 text-foreground" : "size-3.5 opacity-50"} />
      </button>
    </TableHead>
  );
}

interface WorkItemsTableProps {
  items: WorkItem[];
  sort?: string;
  /** Makes the columns the server can sort by clickable. */
  onSort?: (field: SortField) => void;
  /** Adds a tick box to each row. */
  selection?: { ids: ReadonlySet<string>; onChange: (ids: ReadonlySet<string>) => void };
  /** Tells the tables on one page apart. */
  tickAllLabel?: string;
}

export function WorkItemsTable({ items, sort, onSort, selection, tickAllLabel = "Select every work item shown" }: WorkItemsTableProps) {
  // The React Compiler isn't enabled, so this hook's non-memoizable return value is fine here.
  // eslint-disable-next-line react-hooks/incompatible-library
  const table = useReactTable({ data: items, columns, getCoreRowModel: getCoreRowModel(), getRowId: (item) => item.id });

  const slas = useWorkItemSlas(items.map((item) => item.id));

  const ticked = selection ? items.filter((item) => selection.ids.has(item.id)).length : 0;
  const toggle = (id: string) => {
    if (!selection) return;
    const ids = new Set(selection.ids);
    if (!ids.delete(id)) ids.add(id);
    selection.onChange(ids);
  };

  /** Other tables may share the selection, so only this one's rows change. */
  const toggleAll = (on: boolean) => {
    if (!selection) return;
    const ids = new Set(selection.ids);
    for (const item of items) {
      if (on) ids.add(item.id);
      else ids.delete(item.id);
    }
    selection.onChange(ids);
  };

  return (
    <ListedSlasContext value={slas}>
      <Table>
        <TableHeader>
          {table.getHeaderGroups().map((group) => (
            <TableRow key={group.id}>
              {selection && (
                <TableHead className="w-8">
                  <input
                    type="checkbox"
                    aria-label={tickAllLabel}
                    checked={items.length > 0 && ticked === items.length}
                    ref={(box) => {
                      if (box) box.indeterminate = ticked > 0 && ticked < items.length;
                    }}
                    disabled={items.length === 0}
                    onChange={(e) => toggleAll(e.target.checked)}
                  />
                </TableHead>
              )}
              {group.headers.map((header) => {
                const field = sortableFields.find((f) => f === header.column.id);
                const label = header.column.columnDef.header;
                return field && onSort && typeof label === "string" ? (
                  <SortHeader key={header.id} field={field} label={label} sort={sort} onSort={onSort} />
                ) : (
                  <TableHead key={header.id}>{flexRender(label, header.getContext())}</TableHead>
                );
              })}
            </TableRow>
          ))}
        </TableHeader>
        <TableBody>
          {table.getRowModel().rows.length === 0 ? (
            <TableRow>
              <TableCell colSpan={columns.length + (selection ? 1 : 0)} className="py-8 text-center text-muted-foreground">
                No work items.
              </TableCell>
            </TableRow>
          ) : (
            table.getRowModel().rows.map((row) => (
              <TableRow key={row.id}>
                {selection && (
                  <TableCell>
                    <input type="checkbox" aria-label={`Select ${row.original.number}`} checked={selection.ids.has(row.id)} onChange={() => toggle(row.id)} />
                  </TableCell>
                )}
                {row.getVisibleCells().map((cell) => (
                  <TableCell key={cell.id}>{flexRender(cell.column.columnDef.cell, cell.getContext())}</TableCell>
                ))}
              </TableRow>
            ))
          )}
        </TableBody>
      </Table>
    </ListedSlasContext>
  );
}
