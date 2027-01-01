import { Link } from "@tanstack/react-router";
import type { WorkItem } from "@/api/client";
import { StatusBadge } from "@/workItems/WorkItemBadges";
import { EmptyState } from "@/components/ui/states";
import { Inbox } from "lucide-react";
import { RelativeTime } from "@/lib/RelativeTime";
import { rich, t } from "@/i18n/i18n";

/** The requester's items, newest first, with their status in words. Titles render as text, never HTML. */
export function MyRequests({ items }: { items: readonly WorkItem[] }) {
  if (items.length === 0) return <EmptyState icon={Inbox}>{t("You haven't raised any requests yet.")}</EmptyState>;
  return (
    <ul className="divide-y divide-border rounded-md border border-border bg-background shadow-sm">
      {items.map((item) => (
        <li key={item.id} className="flex flex-wrap items-center gap-x-4 gap-y-1 px-4 py-3 even:bg-muted/70">
          <Link to="/portal/requests/$id" params={{ id: item.id }} className="font-medium underline-offset-4 hover:underline">
            <span className="mr-2 font-mono text-muted-foreground">{item.number}</span>
            {item.title}
          </Link>
          <span className="ml-auto">
            <StatusBadge label={item.statusLabel} stateCategory={item.stateCategory} />
          </span>
          <span className="text-xs text-muted-foreground">{rich("Updated {when}", { when: <RelativeTime iso={item.updatedAt} /> })}</span>
        </li>
      ))}
    </ul>
  );
}
