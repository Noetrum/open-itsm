import { Link, Outlet } from "@tanstack/react-router";
import { useMe, useMyApprovals, useUnreadNotificationCount } from "@/api/queries";
import { canApprove } from "@/workItems/approvalModel";
import { canReadCmdb } from "@/cmdb/cmdbModel";
import { canWriteArticles } from "@/knowledge/knowledgeModel";
import { isStaff } from "@/portal/portalModel";
import { useAuth } from "@/auth/authContext";
import { Button } from "@/components/ui/button";

const navLink =
  "rounded-md px-2.5 py-1.5 text-sm text-nav-foreground/80 transition-colors hover:bg-white/10 hover:text-nav-foreground [&.active]:bg-white/15 [&.active]:font-medium [&.active]:text-nav-foreground";

// Only hides the link; the API enforces the permission.
function AutomationLink() {
  const me = useMe();
  if (!me.data?.permissions.some((p) => p.permission === "automation.manage")) return null;
  return (
    <Link to="/automation" className={navLink}>
      Automation
    </Link>
  );
}

function CmdbLink() {
  const me = useMe();
  if (!canReadCmdb(me.data)) return null;
  return (
    <Link to="/cmdb" className={navLink}>
      CMDB
    </Link>
  );
}

function ApprovalsLink() {
  const me = useMe();
  const allowed = canApprove(me.data);
  const pending = useMyApprovals({ enabled: allowed });
  if (!allowed) return null;
  const count = pending.data?.length ?? 0;
  return (
    <Link to="/approvals" className={navLink}>
      Approvals
      {count > 0 && (
        <span className="ml-1 rounded-full bg-amber-400 px-1.5 py-0.5 text-xs font-semibold text-amber-950" aria-label={`${count} waiting`}>
          {count}
        </span>
      )}
    </Link>
  );
}

function ApprovalPoliciesLink() {
  const me = useMe();
  if (!me.data?.permissions.some((p) => p.permission === "approvals.manage")) return null;
  return (
    <Link to="/approval-policies" className={navLink}>
      Change approval
    </Link>
  );
}

function DashboardLink() {
  const me = useMe();
  if (!me.data?.permissions.some((p) => p.permission === "reports.read")) return null;
  return (
    <Link to="/dashboard" className={navLink}>
      Dashboard
    </Link>
  );
}

function QuickActionsLink() {
  const me = useMe();
  if (!me.data?.permissions.some((p) => p.permission === "metadata.manage")) return null;
  return (
    <Link to="/quick-actions" className={navLink}>
      Quick actions
    </Link>
  );
}

function MetadataPackageLink() {
  const me = useMe();
  if (!me.data?.permissions.some((p) => p.permission === "metadata.manage")) return null;
  return (
    <Link to="/metadata-package" className={navLink}>
      Packages
    </Link>
  );
}

function AuditLink() {
  const me = useMe();
  if (!me.data?.permissions.some((p) => p.permission === "audit.read")) return null;
  return (
    <Link to="/audit" className={navLink}>
      Audit
    </Link>
  );
}

function IntegrationsLink() {
  const me = useMe();
  if (!me.data?.permissions.some((p) => p.permission === "integrations.manage")) return null;
  return (
    <Link to="/integrations" className={navLink}>
      Integrations
    </Link>
  );
}

function RolesLink() {
  const me = useMe();
  if (!me.data?.permissions.some((p) => p.permission === "roles.read")) return null;
  return (
    <Link to="/roles" className={navLink}>
      Roles
    </Link>
  );
}

function SlaLink() {
  const me = useMe();
  if (!me.data?.permissions.some((p) => p.permission === "sla.manage")) return null;
  return (
    <Link to="/sla" className={navLink}>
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
        <Link to="/work-items" className={navLink}>
          Work items
        </Link>
      )}
      <Link to="/portal" className={navLink}>
        {isStaff(me.data) ? "Portal" : "My requests"}
      </Link>
      {isStaff(me.data) && (
        <Link to="/change-calendar" className={navLink}>
          Changes
        </Link>
      )}
      {(isStaff(me.data) || canWriteArticles(me.data)) && (
        <Link to="/knowledge" className={navLink}>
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
    <Link to="/notifications" className={navLink}>
      Notifications
      {count > 0 && (
        <span className="ml-1 rounded-full bg-amber-400 px-1.5 py-0.5 text-xs font-semibold text-amber-950" aria-label={`${count} unread`}>
          {count > 99 ? "99+" : count}
        </span>
      )}
    </Link>
  );
}

function Logo() {
  return <span aria-hidden className="inline-block size-5 rounded-md bg-gradient-to-br from-sky-400 to-indigo-500 ring-1 ring-white/30" />;
}

export function RootLayout() {
  const { state, signIn, signOut } = useAuth();

  if (state.status === "loading") return <p className="p-8 text-muted-foreground">Signing in…</p>;

  if (state.status === "signedOut") {
    return (
      <main className="grid min-h-screen place-items-center bg-gradient-to-br from-nav to-primary p-8">
        <div className="grid w-full max-w-sm gap-4 rounded-lg bg-background p-8 text-center shadow-lg">
          <h1 className="flex items-center justify-center gap-2 text-2xl font-semibold">
            <Logo />
            Noetrum
          </h1>
          <p className="text-sm text-muted-foreground">IT service management</p>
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
      <header className="bg-nav text-nav-foreground shadow-sm">
        <nav className="mx-auto flex max-w-6xl flex-wrap items-center gap-1 px-6 py-2.5">
          <span className="mr-4 flex items-center gap-2 font-semibold">
            <Logo />
            Noetrum
          </span>
          <MainLinks />
          <CmdbLink />
          <ApprovalsLink />
          <NotificationsLink />
          <AutomationLink />
          <DashboardLink />
              <SlaLink />
              <QuickActionsLink />
              <MetadataPackageLink />
              <AuditLink />
              <IntegrationsLink />
              <RolesLink />
          <ApprovalPoliciesLink />
          <span className="ml-auto text-sm text-nav-foreground/80">{state.user.profile.name ?? state.user.profile.preferred_username}</span>
          <Button variant="ghost" size="sm" className="text-nav-foreground hover:bg-white/10" onClick={() => void signOut()}>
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
