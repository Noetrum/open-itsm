import { Link } from "@tanstack/react-router";
import type { AppNotification } from "@/api/queries";
import { EmptyState } from "@/components/ui/states";
import { BellOff } from "lucide-react";
import { locale, t } from "@/i18n/i18n";

/** Approvals are decided on their own page: approvers often can't open the item itself. */
const approvalKinds: readonly string[] = ["ApprovalRequested", "ApprovalReminder"];
const linkClass = "font-medium underline-offset-4 hover:underline";

const dateFormat = new Intl.DateTimeFormat(locale(), { dateStyle: "medium", timeStyle: "short" });

export function NotificationList({ items, onOpen }: { items: AppNotification[]; onOpen: (notification: AppNotification) => void }) {
  if (items.length === 0) return <EmptyState icon={BellOff}>{t("You're all caught up.")}</EmptyState>;
  return (
    <ul aria-label={t("Notifications")} className="grid gap-2">
      {items.map((n) => (
        <li key={n.id} className={n.readAt ? "rounded-md border border-border p-3" : "rounded-md border border-primary/40 bg-primary/5 p-3"}>
          <div className="flex flex-wrap items-center gap-2 text-sm">
            {!n.readAt && <span className="sr-only">{t("Unread:")}</span>}
            {n.kind === "ItemsExpiring" ? (
              n.configurationItemId ? (
                <Link to="/cmdb/$id" params={{ id: n.configurationItemId }} onClick={() => onOpen(n)} className={linkClass}>
                  {n.summary}
                </Link>
              ) : (
                <Link to="/cmdb" search={{ expiring: true }} onClick={() => onOpen(n)} className={linkClass}>
                  {n.summary}
                </Link>
              )
            ) : approvalKinds.includes(n.kind) ? (
              <Link to="/approvals" onClick={() => onOpen(n)} className={linkClass}>
                {n.summary}
              </Link>
            ) : (
              <Link to="/work-items/$id" params={{ id: n.workItemId }} onClick={() => onOpen(n)} className={linkClass}>
                {n.summary}
              </Link>
            )}
            <time dateTime={n.createdAt} className="ml-auto text-xs text-muted-foreground">
              {dateFormat.format(new Date(n.createdAt))}
            </time>
          </div>
          {n.workItemNumber !== "" && (
            <p className="text-sm text-muted-foreground">
              {n.workItemNumber}: {n.itemTitle}
            </p>
          )}
          {n.excerpt && <p className="mt-1 text-sm">{n.kind === "ItemsExpiring" ? n.excerpt : `“${n.excerpt}”`}</p>}
        </li>
      ))}
    </ul>
  );
}
