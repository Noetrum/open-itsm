import { waitingChats } from "@/chat/chatModel";
import {
  Blocks,
  BookOpen,
  CalendarDays,
  CalendarSync,
  ChartColumn,
  ClipboardCheck,
  Columns3,
  FileClock,
  Gauge,
  LayoutDashboard,
  List,
  Megaphone,
  MessagesSquare,
  LifeBuoy,
  Package,
  Server,
  Settings,
  Shapes,
  ShieldCheck,
  ShoppingBag,
  Stamp,
  Terminal,
  Ticket,
  UserCheck,
  Workflow,
  type LucideIcon,
} from "lucide-react";
import type { useMe } from "@/api/queries";
import { canReadCmdb } from "@/cmdb/cmdbModel";
import { canWriteArticles } from "@/knowledge/knowledgeModel";
import { isStaff } from "@/portal/portalModel";
import { canApprove } from "@/workItems/approvalModel";
import { t } from "@/i18n/i18n";

type Me = ReturnType<typeof useMe>["data"];

/** The pages people set the service desk up with, each needing one of its permissions. */
const adminSections = [
  {
    title: t("Process"),
    links: [
      { to: "/automation", label: t("Automation"), icon: Workflow, permissions: ["automation.manage"] },
      { to: "/commands", label: t("Commands"), icon: Terminal, permissions: ["metadata.manage"] },
      { to: "/automatic-assignment", label: t("Assignment"), icon: UserCheck, permissions: ["queues.manage"] },
      { to: "/recurring-tickets", label: t("Recurring tickets"), icon: CalendarSync, permissions: ["workitems.schedule"] },
      { to: "/sla", label: t("SLAs"), icon: Gauge, permissions: ["sla.manage"] },
      { to: "/approval-policies", label: t("Approval policies"), icon: Stamp, permissions: ["approvals.manage"] },
      { to: "/announcements", label: t("Announcements"), icon: Megaphone, permissions: ["announcements.manage"] },
      { to: "/catalog-items", label: t("Catalog"), icon: ShoppingBag, permissions: ["catalog.manage"] },
    ],
  },
  {
    title: t("Data"),
    links: [
      { to: "/types", label: t("Types and fields"), icon: Shapes, permissions: ["metadata.manage", "rules.manage"] },
      { to: "/lists", label: t("Value lists"), icon: List, permissions: ["metadata.manage"] },
      { to: "/list-columns", label: t("List columns"), icon: Columns3, permissions: ["metadata.manage"] },
    ],
  },
  {
    title: t("System"),
    links: [
      { to: "/roles", label: t("Roles"), icon: ShieldCheck, permissions: ["roles.read"] },
      { to: "/integrations", label: t("Integrations"), icon: Blocks, permissions: ["integrations.manage"] },
      { to: "/metadata-package", label: t("Packages"), icon: Package, permissions: ["metadata.manage"] },
      { to: "/settings", label: t("Settings"), icon: Settings, permissions: ["system.manage"] },
      { to: "/audit", label: t("Audit"), icon: FileClock, permissions: ["audit.read"] },
    ],
  },
] as const;

const mainLinks = {
  workItems: { to: "/work-items", label: t("Work items"), icon: Ticket },
  approvals: { to: "/approvals", label: t("Approvals"), icon: ClipboardCheck },
  chats: { to: "/chats", label: t("Chats"), icon: MessagesSquare },
  changes: { to: "/change-calendar", label: t("Changes"), icon: CalendarDays },
  knowledge: { to: "/knowledge", label: t("Knowledge"), icon: BookOpen },
  cmdb: { to: "/cmdb", label: t("CMDB"), icon: Server },
  portal: { to: "/portal", label: t("Portal"), icon: LifeBuoy },
  dashboard: { to: "/dashboard", label: t("Dashboard"), icon: LayoutDashboard },
  reports: { to: "/reports", label: t("Reports"), icon: ChartColumn },
} as const;

type AdminLink = (typeof adminSections)[number]["links"][number];
type MainLink = (typeof mainLinks)[keyof typeof mainLinks];

export interface NavLink {
  to: AdminLink["to"] | MainLink["to"];
  label: string;
  icon: LucideIcon;
  /** Things waiting there. */
  count?: number;
}
export interface NavSection {
  title: string;
  links: readonly NavLink[];
}
export interface Navigation {
  main: readonly NavSection[];
  admin: readonly NavSection[];
  /** People with only the portal get a plain top bar instead of a sidebar. */
  portalOnly: boolean;
  /** They work on tickets, so the account menu lets them pause automatic assignment. */
  staff: boolean;
}

/** What live chat needs: whether it's on, and how many want attention. */
export interface Chats {
  isEnabled: boolean;
  items: readonly { hasUnseen: boolean }[];
}

/** The links someone gets. Only hides them; the API enforces access. */
export function navigationFor(me: Me, pendingApprovals: number, chats?: Chats): Navigation {
  const staff = isStaff(me);
  const holds = (permissions: readonly string[]) => me?.permissions.some((p) => permissions.includes(p.permission)) ?? false;
  const when = (shown: boolean, link: NavLink) => (shown ? [link] : []);
  // Managers approve requests without any role, so the link also appears when something is waiting.
  const approvals = when(canApprove(me) || pendingApprovals > 0, { ...mainLinks.approvals, count: pendingApprovals });
  const knowledge = when(staff || canWriteArticles(me), mainLinks.knowledge);
  const cmdb = when(canReadCmdb(me), mainLinks.cmdb);
  const reporting = holds(["reports.read"]);
  const insights = [...when(reporting, mainLinks.dashboard), ...when(reporting, mainLinks.reports)];
  const admin = adminSections
    .map((s) => ({ title: s.title, links: s.links.filter((l) => holds(l.permissions)) }))
    .filter((s) => s.links.length > 0);

  if (!staff && knowledge.length + cmdb.length + insights.length + admin.length === 0) {
    return { main: [{ title: t("Main"), links: [{ ...mainLinks.portal, label: t("My requests") }, ...approvals] }], admin: [], portalOnly: true, staff };
  }
  const main = [
    { title: t("Work"), links: [...when(staff, mainLinks.workItems), ...when(chats?.isEnabled ?? false, { ...mainLinks.chats, count: chats && waitingChats(chats) }), ...approvals, ...when(staff, mainLinks.changes)] },
    { title: t("Resources"), links: [...knowledge, ...cmdb, { ...mainLinks.portal, label: staff ? t("Portal") : t("My requests") }] },
    { title: t("Insights"), links: insights },
  ].filter((s) => s.links.length > 0);
  return { main, admin, portalOnly: false, staff };
}
