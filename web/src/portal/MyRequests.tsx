import { Link } from "@tanstack/react-router";
import type { WorkItem } from "@/api/client";

const dateFormat = new Intl.DateTimeFormat(undefined, { dateStyle: "medium" });

/** The requester's items, newest first, with their status in words. Titles render as text, never HTML. */
export function MyRequests({ items }: { items: readonly WorkItem[] }) {
  if (items.length === 0) return <p className="text-muted-foreground">You haven&apos;t raised any requests yet.</p>;
  return (
    <ul className="divide-y divide-border rounded-md border border-border">
      {items.map((item) => (
        <li key={item.id} className="flex flex-wrap items-baseline gap-x-4 gap-y-1 px-4 py-3">
          <Link to="/portal/requests/$id" params={{ id: item.id }} className="font-medium underline-offset-4 hover:underline">
            <span className="mr-2 font-mono text-muted-foreground">{item.number}</span>
            {item.title}
          </Link>
          <span className="ml-auto text-sm">{item.statusLabel}</span>
          <span className="text-xs text-muted-foreground">Updated {dateFormat.format(new Date(item.updatedAt))}</span>
        </li>
      ))}
    </ul>
  );
}
