import { Link, Outlet, useRouterState } from "@tanstack/react-router";
import { useRef } from "react";
import { focusFirstError } from "@/a11y/focusFirstError";
import { usePageAnnouncements } from "@/a11y/usePageAnnouncements";
import { ThemeSelect } from "@/theme/ThemeSelect";
import { useMe, useMyApprovals, useUnreadNotificationCount } from "@/api/queries";
import { canApprove } from "@/workItems/approvalModel";
import { canReadCmdb } from "@/cmdb/cmdbModel";
import { canWriteArticles } from "@/knowledge/knowledgeModel";
import { isStaff } from "@/portal/portalModel";
import { useAuth } from "@/auth/authContext";
import { DisclosureMenu, menuLink } from "@/components/DisclosureMenu";
import { Button } from "@/components/ui/button";
import { cn } from "@/lib/utils";

const navLink =
  "rounded-md px-2.5 py-1.5 text-sm text-nav-foreground/80 transition-colors hover:bg-white/10 hover:text-nav-foreground [&.active]:bg-white/15 [&.active]:font-medium [&.active]:text-nav-foreground";

/** The pages people set the service desk up with, each needing one of its permissions. Only hides links; the API enforces it. */
const adminSections = [
  {
    title: "Process",
    links: [
      { to: "/automation", label: "Automation", permissions: ["automation.manage"] },
      { to: "/commands", label: "Commands", permissions: ["metadata.manage"] },
      { to: "/sla", label: "SLAs", permissions: ["sla.manage"] },
      { to: "/approval-policies", label: "Approval policies", permissions: ["approvals.manage"] },
      { to: "/catalog-items", label: "Catalog", permissions: ["catalog.manage"] },
    ],
  },
  {
    title: "Data",
    links: [
      { to: "/types", label: "Types and fields", permissions: ["metadata.manage", "rules.manage"] },
      { to: "/lists", label: "Value lists", permissions: ["metadata.manage"] },
    ],
  },
  {
    title: "System",
    links: [
      { to: "/roles", label: "Roles", permissions: ["roles.read"] },
      { to: "/integrations", label: "Integrations", permissions: ["integrations.manage"] },
      { to: "/metadata-package", label: "Packages", permissions: ["metadata.manage"] },
      { to: "/settings", label: "Settings", permissions: ["system.manage"] },
      { to: "/audit", label: "Audit", permissions: ["audit.read"] },
    ],
  },
] as const;

function AdminMenu() {
  const me = useMe();
  const path = useRouterState({ select: (s) => s.location.pathname });
  const sections = adminSections
    .map((section) => ({ ...section, links: section.links.filter((l) => me.data?.permissions.some((p) => (l.permissions as readonly string[]).includes(p.permission))) }))
    .filter((section) => section.links.length > 0);
  if (sections.length === 0) return null;
  const here = sections.some((section) => section.links.some((l) => path === l.to || path.startsWith(`${l.to}/`)));
  return (
    <DisclosureMenu label="Admin" variant="ghost" className={cn(navLink, "h-auto gap-1 font-normal focus-visible:outline-nav-foreground", here && "active")}>
      {sections.map((section) => (
        <div key={section.title}>
          <p className="px-3 pt-2 pb-1 text-xs font-medium text-muted-foreground">{section.title}</p>
          <ul aria-label={section.title}>
            {section.links.map((l) => (
              <li key={l.to}>
                <Link to={l.to} className={cn(menuLink, "[&.active]:font-medium [&.active]:text-primary")}>
                  {l.label}
                </Link>
              </li>
            ))}
          </ul>
        </div>
      ))}
    </DisclosureMenu>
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
  const pending = useMyApprovals();
  const count = pending.data?.length ?? 0;
  // Managers approve requests without any role, so the link also appears when something is waiting.
  if (!canApprove(me.data) && count === 0) return null;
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

function DashboardLink() {
  const me = useMe();
  if (!me.data?.permissions.some((p) => p.permission === "reports.read")) return null;
  return (
    <Link to="/dashboard" className={navLink}>
      Dashboard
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
  // Decorative: the product name is always written next to it.
  return <img src="/noetrum.svg" alt="" className="size-6" />;
}

/** The page area: where the skip link goes, and where a new page or a form's mistakes are announced. */
function Main() {
  const main = useRef<HTMLElement>(null);
  // The resolved location, not the requested one: the old page stays up while the new one's code loads.
  usePageAnnouncements(main, useRouterState({ select: (s) => s.resolvedLocation?.pathname }));
  return (
    <main id="main" ref={main} tabIndex={-1} onSubmit={focusFirstError} className="mx-auto max-w-6xl px-6 py-6">
      <Outlet />
    </main>
  );
}

export function RootLayout() {
  const { state, signIn, signOut } = useAuth();

  if (state.status === "loading") return <p role="status" className="p-8 text-muted-foreground">Signing in…</p>;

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
      {/* A button rather than a #main link, which the router would treat as navigation. */}
      <button
        type="button"
        className="sr-only focus:not-sr-only focus:fixed focus:top-2 focus:left-2 focus:z-50 focus:rounded-md focus:bg-background focus:px-4 focus:py-2 focus:text-sm focus:font-medium focus:text-foreground"
        onClick={() => document.getElementById("main")?.focus()}
      >
        Skip to content
      </button>
      <header className="bg-nav text-nav-foreground shadow-sm">
        <nav aria-label="Main" className="mx-auto flex max-w-6xl flex-wrap items-center gap-1 px-6 py-2.5">
          <span className="mr-4 flex items-center gap-2 font-semibold">
            <Logo />
            Noetrum
          </span>
          <MainLinks />
          <CmdbLink />
          <ApprovalsLink />
          <NotificationsLink />
          <DashboardLink />
          <AdminMenu />
          <div className="ml-auto flex items-center gap-2">
            <span className="text-sm text-nav-foreground/80">{state.user.profile.name ?? state.user.profile.preferred_username}</span>
            <ThemeSelect />
            <Button variant="ghost" size="sm" className="text-nav-foreground hover:bg-white/10 focus-visible:outline-nav-foreground" onClick={() => void signOut()}>
              Sign out
            </Button>
          </div>
        </nav>
      </header>
      <Main />
    </div>
  );
}
