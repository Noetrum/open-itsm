import {
  useMarkAllNotificationsRead,
  useMarkNotificationRead,
  useNotificationPreferences,
  useNotifications,
  useSaveNotificationPreferences,
} from "@/api/queries";
import { Button } from "@/components/ui/button";
import { Card } from "@/components/ui/card";
import { EmailPreferences } from "@/notifications/EmailPreferences";
import { NotificationList } from "@/notifications/NotificationList";

export function NotificationsPage() {
  const notifications = useNotifications();
  const markRead = useMarkNotificationRead();
  const markAll = useMarkAllNotificationsRead();
  const preferences = useNotificationPreferences();
  const savePreferences = useSaveNotificationPreferences();
  const unread = notifications.data?.pages[0]?.unreadCount ?? 0;

  return (
    <section className="grid gap-6 lg:grid-cols-[1fr_20rem]">
      <div className="grid content-start gap-3">
        <div className="flex items-end justify-between gap-4">
          <h1 className="text-xl font-semibold">Notifications</h1>
          <Button variant="outline" size="sm" disabled={unread === 0 || markAll.isPending} onClick={() => markAll.mutate()}>
            Mark all read
          </Button>
        </div>
        {notifications.isPending ? (
          <p role="status" className="text-muted-foreground">Loading…</p>
        ) : notifications.isError ? (
          <p role="alert" className="text-destructive">
            {notifications.error.message}
          </p>
        ) : (
          <>
            <NotificationList
              items={notifications.data.pages.flatMap((p) => p.items)}
              onOpen={(n) => {
                if (!n.readAt) markRead.mutate(n.id);
              }}
            />
            {notifications.hasNextPage && (
              <Button variant="outline" onClick={() => void notifications.fetchNextPage()} disabled={notifications.isFetchingNextPage}>
                {notifications.isFetchingNextPage ? "Loading…" : "Load older"}
              </Button>
            )}
          </>
        )}
      </div>

      <Card className="h-fit">
        {preferences.data && !preferences.data.emailAvailable ? (
          <p className="text-sm text-muted-foreground">This installation doesn't send email yet; notifications appear here.</p>
        ) : preferences.data ? (
          <>
            <EmailPreferences
              muted={preferences.data.emailMuted}
              disabled={savePreferences.isPending}
              onChange={(muted) => savePreferences.mutate(muted)}
            />
            {savePreferences.isError && (
              <p role="alert" className="mt-2 text-sm text-destructive">
                {savePreferences.error.message}
              </p>
            )}
          </>
        ) : null}
      </Card>
    </section>
  );
}
