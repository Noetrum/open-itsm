import { Link } from "@tanstack/react-router";
import type { AppNotification } from "@/api/queries";

const dateFormat = new Intl.DateTimeFormat(undefined, { dateStyle: "medium", timeStyle: "short" });

export function NotificationList({ items, onOpen }: { items: AppNotification[]; onOpen: (notification: AppNotification) => void }) {
  if (items.length === 0) return <p className="text-sm text-muted-foreground">You're all caught up.</p>;
  return (
    <ul aria-label="Notifications" className="grid gap-2">
      {items.map((n) => (
        <li key={n.id} className={n.readAt ? "rounded-md border border-border p-3" : "rounded-md border border-primary/40 bg-primary/5 p-3"}>
          <div className="flex flex-wrap items-center gap-2 text-sm">
            {!n.readAt && <span className="sr-only">Unread:</span>}
            <Link
              to="/work-items/$id"
              params={{ id: n.workItemId }}
              onClick={() => onOpen(n)}
              className="font-medium underline-offset-4 hover:underline"
            >
              {n.summary}
            </Link>
            <time dateTime={n.createdAt} className="ml-auto text-xs text-muted-foreground">
              {dateFormat.format(new Date(n.createdAt))}
            </time>
          </div>
          <p className="text-sm text-muted-foreground">
            {n.workItemNumber}: {n.itemTitle}
          </p>
          {n.excerpt && <p className="mt-1 text-sm">“{n.excerpt}”</p>}
        </li>
      ))}
    </ul>
  );
}
