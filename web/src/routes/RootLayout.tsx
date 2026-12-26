import { Link, Outlet } from "@tanstack/react-router";
import { useMe, useUnreadNotificationCount } from "@/api/queries";
import { canReadCmdb } from "@/cmdb/cmdbModel";
import { canWriteArticles } from "@/knowledge/knowledgeModel";
import { isStaff } from "@/portal/portalModel";
import { useAuth } from "@/auth/authContext";
import { Button } from "@/components/ui/button";

// Only hides the link; the API enforces the permission.
function AutomationLink() {
  const me = useMe();
  if (!me.data?.permissions.some((p) => p.permission === "automation.manage")) return null;
  return (
    <Link to="/automation" className="text-sm [&.active]:font-semibold">
      Automation
    </Link>
  );
}

function CmdbLink() {
  const me = useMe();
  if (!canReadCmdb(me.data)) return null;
  return (
    <Link to="/cmdb" className="text-sm [&.active]:font-semibold">
      CMDB
    </Link>
  );
}

function SlaLink() {
  const me = useMe();
  if (!me.data?.permissions.some((p) => p.permission === "sla.manage")) return null;
  return (
    <Link to="/sla" className="text-sm [&.active]:font-semibold">
      SLAs
    </Link>
  );
}

// The console is for staff; everyone gets the portal. Only hides links; the API enforces access.
function MainLinks() {
  const me = useMe();
  return (
    <>
      {isStaff(me.data) && (
        <Link to="/work-items" className="text-sm [&.active]:font-semibold">
          Work items
        </Link>
      )}
      <Link to="/portal" className="text-sm [&.active]:font-semibold">
        {isStaff(me.data) ? "Portal" : "My requests"}
      </Link>
      {(isStaff(me.data) || canWriteArticles(me.data)) && (
        <Link to="/knowledge" className="text-sm [&.active]:font-semibold">
          Knowledge
        </Link>
      )}
    </>
  );
}

function NotificationsLink() {
  const unread = useUnreadNotificationCount();
  const count = unread.data ?? 0;
  return (
    <Link to="/notifications" className="text-sm [&.active]:font-semibold">
      Notifications
      {count > 0 && (
        <span className="ml-1 rounded-full bg-primary px-1.5 py-0.5 text-xs text-primary-foreground" aria-label={`${count} unread`}>
          {count > 99 ? "99+" : count}
        </span>
      )}
    </Link>
  );
}

export function RootLayout() {
  const { state, signIn, signOut } = useAuth();

  if (state.status === "loading") return <p className="p-8 text-muted-foreground">Signing in…</p>;

  if (state.status === "signedOut") {
    return (
      <main className="grid min-h-screen place-items-center p-8">
        <div className="grid gap-4 text-center">
          <h1 className="text-2xl font-semibold">Noetrum</h1>
          {state.error && (
            <p role="alert" className="text-sm text-destructive">
              {state.error}
            </p>
          )}
          <Button onClick={() => void signIn()}>Sign in</Button>
        </div>
      </main>
    );
  }

  return (
    <div className="min-h-screen">
      <header className="border-b border-border">
        <nav className="mx-auto flex max-w-6xl items-center gap-6 px-6 py-3">
          <span className="font-semibold">Noetrum</span>
          <MainLinks />
          <CmdbLink />
          <NotificationsLink />
          <AutomationLink />
          <SlaLink />
          <span className="ml-auto text-sm text-muted-foreground">{state.user.profile.name ?? state.user.profile.preferred_username}</span>
          <Button variant="ghost" size="sm" onClick={() => void signOut()}>
            Sign out
          </Button>
        </nav>
      </header>
      <main className="mx-auto max-w-6xl px-6 py-6">
        <Outlet />
      </main>
    </div>
  );
}
