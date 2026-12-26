import { createRootRoute, createRoute, createRouter, redirect } from "@tanstack/react-router";
import { AutomationRulePage, NewAutomationRulePage } from "./AutomationRulePage";
import { AutomationRulesPage } from "./AutomationRulesPage";
import { NewWorkItemPage } from "./NewWorkItemPage";
import { ApprovalPoliciesPage, ApprovalPolicyPage, NewApprovalPolicyPage } from "./ApprovalPoliciesPage";
import { ApprovalsPage } from "./ApprovalsPage";
import { ChangeCalendarPage } from "./ChangeCalendarPage";
import { AuditLogPage } from "./AuditLogPage";
import { EmailIntakePage } from "./EmailIntakePage";
import { GroupPage, GroupsPage } from "./GroupsPage";
import { RoleAssignmentsPage } from "./RoleAssignmentsPage";
import { NewRolePage, RolePage, RolesPage } from "./RolesPage";
import { IntegrationClientPage } from "./IntegrationClientPage";
import { IntegrationsPage } from "./IntegrationsPage";
import { WebhookPage, WebhooksPage } from "./WebhooksPage";
import { MetadataPackagePage } from "./MetadataPackagePage";
import { QuickActionsPage } from "./QuickActionsPage";
import { DashboardPage } from "./DashboardPage";
import { CmdbIdentificationPage } from "./CmdbIdentificationPage";
import { CmdbImportPage } from "./CmdbImportPage";
import { CiPage, CmdbPage, NewCiPage } from "./CmdbPage";
import { HomeRedirect } from "./HomeRedirect";
import { ArticlePage, KnowledgePage, NewArticlePage } from "./KnowledgePage";
import { NotificationsPage } from "./NotificationsPage";
import { PortalArticlePage } from "./PortalArticlePage";
import { PortalPage } from "./PortalPage";
import { RootLayout } from "./RootLayout";
import { NewSlaCalendarPage, SlaCalendarPage } from "./SlaCalendarPage";
import { SlaPage } from "./SlaPage";
import { NewSlaPolicyPage, SlaPolicyPage } from "./SlaPolicyPage";
import { WorkItemPage } from "./WorkItemPage";
import { WorkItemsPage } from "./WorkItemsPage";

const rootRoute = createRootRoute({ component: RootLayout });

// Staff land on the console and everyone else on the portal; that needs the caller's permissions, so it's a component.
const indexRoute = createRoute({ getParentRoute: () => rootRoute, path: "/", component: HomeRedirect });

const workItemsRoute = createRoute({ getParentRoute: () => rootRoute, path: "/work-items", component: WorkItemsPage });

const typeKeyPattern = /^[a-z][a-z0-9_]{0,63}$/;

const newWorkItemRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/work-items/new",
  validateSearch: (search: Record<string, unknown>): { type: string } => ({
    type: typeof search.type === "string" && typeKeyPattern.test(search.type) ? search.type : "incident",
  }),
  component: function NewWorkItemRoute() {
    const { type } = newWorkItemRoute.useSearch();
    return <NewWorkItemPage typeKey={type} />;
  },
});

const uuidPattern = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

const workItemRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/work-items/$id",
  beforeLoad: ({ params }) => {
    if (!uuidPattern.test(params.id)) throw redirect({ to: "/work-items" });
  },
  component: function WorkItemRoute() {
    const { id } = workItemRoute.useParams();
    return <WorkItemPage id={id} />;
  },
});

const portalRoute = createRoute({ getParentRoute: () => rootRoute, path: "/portal", component: PortalPage });

const portalNewRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/portal/new",
  validateSearch: (search: Record<string, unknown>): { type: string } => ({
    type: typeof search.type === "string" && typeKeyPattern.test(search.type) ? search.type : "incident",
  }),
  component: function PortalNewRoute() {
    const { type } = portalNewRoute.useSearch();
    return <NewWorkItemPage typeKey={type} portal />;
  },
});

const portalRequestRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/portal/requests/$id",
  beforeLoad: ({ params }) => {
    if (!uuidPattern.test(params.id)) throw redirect({ to: "/portal" });
  },
  component: function PortalRequestRoute() {
    const { id } = portalRequestRoute.useParams();
    return <WorkItemPage id={id} portal />;
  },
});

const portalArticleRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/portal/articles/$id",
  beforeLoad: ({ params }) => {
    if (!uuidPattern.test(params.id)) throw redirect({ to: "/portal" });
  },
  component: function PortalArticleRoute() {
    const { id } = portalArticleRoute.useParams();
    return <PortalArticlePage id={id} />;
  },
});

const knowledgeRoute = createRoute({ getParentRoute: () => rootRoute, path: "/knowledge", component: KnowledgePage });

const newArticleRoute = createRoute({ getParentRoute: () => rootRoute, path: "/knowledge/new", component: NewArticlePage });

const articleRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/knowledge/$id",
  beforeLoad: ({ params }) => {
    if (!uuidPattern.test(params.id)) throw redirect({ to: "/knowledge" });
  },
  component: function ArticleRoute() {
    const { id } = articleRoute.useParams();
    return <ArticlePage id={id} />;
  },
});

const cmdbRoute = createRoute({ getParentRoute: () => rootRoute, path: "/cmdb", component: CmdbPage });

const newCiRoute = createRoute({ getParentRoute: () => rootRoute, path: "/cmdb/new", component: NewCiPage });

const cmdbImportRoute = createRoute({ getParentRoute: () => rootRoute, path: "/cmdb/import", component: CmdbImportPage });
const cmdbIdentificationRoute = createRoute({ getParentRoute: () => rootRoute, path: "/cmdb/identification", component: CmdbIdentificationPage });

const ciRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/cmdb/$id",
  beforeLoad: ({ params }) => {
    if (!uuidPattern.test(params.id)) throw redirect({ to: "/cmdb" });
  },
  component: function CiRoute() {
    const { id } = ciRoute.useParams();
    return <CiPage id={id} />;
  },
});

const notificationsRoute = createRoute({ getParentRoute: () => rootRoute, path: "/notifications", component: NotificationsPage });

const approvalsRoute = createRoute({ getParentRoute: () => rootRoute, path: "/approvals", component: ApprovalsPage });

const dashboardRoute = createRoute({ getParentRoute: () => rootRoute, path: "/dashboard", component: DashboardPage });

const quickActionsRoute = createRoute({ getParentRoute: () => rootRoute, path: "/quick-actions", component: QuickActionsPage });
const metadataPackageRoute = createRoute({ getParentRoute: () => rootRoute, path: "/metadata-package", component: MetadataPackagePage });
const auditRoute = createRoute({ getParentRoute: () => rootRoute, path: "/audit", component: AuditLogPage });
const emailIntakeRoute = createRoute({ getParentRoute: () => rootRoute, path: "/email-intake", component: EmailIntakePage });

const rolesRoute = createRoute({ getParentRoute: () => rootRoute, path: "/roles", component: RolesPage });

const groupsRoute = createRoute({ getParentRoute: () => rootRoute, path: "/groups", component: GroupsPage });

const groupRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/groups/$id",
  beforeLoad: ({ params }) => {
    if (!uuidPattern.test(params.id)) throw redirect({ to: "/groups" });
  },
  component: function GroupRoute() {
    const { id } = groupRoute.useParams();
    return <GroupPage key={id} id={id} />;
  },
});

const newRoleRoute = createRoute({ getParentRoute: () => rootRoute, path: "/new-role", component: NewRolePage });

const roleRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/roles/$key",
  component: function RoleRoute() {
    const { key } = roleRoute.useParams();
    return <RolePage key={key} roleKey={key} />;
  },
});

const roleAssignmentsRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/role-assignments",
  validateSearch: (search: Record<string, unknown>): { role?: string } =>
    typeof search.role === "string" && /^[a-z][a-z0-9_]{1,62}$/.test(search.role) ? { role: search.role } : {},
  component: function RoleAssignmentsRoute() {
    const { role } = roleAssignmentsRoute.useSearch();
    return <RoleAssignmentsPage key={role ?? ""} role={role} />;
  },
});

const integrationsRoute = createRoute({ getParentRoute: () => rootRoute, path: "/integrations", component: IntegrationsPage });

const integrationClientRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/integrations/clients/$clientId",
  component: function IntegrationClientRoute() {
    const { clientId } = integrationClientRoute.useParams();
    return <IntegrationClientPage key={clientId} clientId={clientId} />;
  },
});

const webhooksRoute = createRoute({ getParentRoute: () => rootRoute, path: "/integrations/webhooks", component: WebhooksPage });

const webhookRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/integrations/webhooks/$id",
  component: function WebhookRoute() {
    const { id } = webhookRoute.useParams();
    return <WebhookPage key={id} id={id} />;
  },
});

const changeCalendarRoute = createRoute({ getParentRoute: () => rootRoute, path: "/change-calendar", component: ChangeCalendarPage });

const approvalPoliciesRoute = createRoute({ getParentRoute: () => rootRoute, path: "/approval-policies", component: ApprovalPoliciesPage });

const newApprovalPolicyRoute = createRoute({ getParentRoute: () => rootRoute, path: "/approval-policies/new", component: NewApprovalPolicyPage });

const approvalPolicyRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/approval-policies/$key",
  component: function ApprovalPolicyRoute() {
    const { key } = approvalPolicyRoute.useParams();
    return <ApprovalPolicyPage policyKey={key} />;
  },
});

const automationRoute = createRoute({ getParentRoute: () => rootRoute, path: "/automation", component: AutomationRulesPage });

const newAutomationRuleRoute = createRoute({ getParentRoute: () => rootRoute, path: "/automation/new", component: NewAutomationRulePage });

const automationRuleRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/automation/$key",
  component: function AutomationRuleRoute() {
    const { key } = automationRuleRoute.useParams();
    return <AutomationRulePage ruleKey={key} />;
  },
});

const slaRoute = createRoute({ getParentRoute: () => rootRoute, path: "/sla", component: SlaPage });

const newSlaCalendarRoute = createRoute({ getParentRoute: () => rootRoute, path: "/sla/calendars/new", component: NewSlaCalendarPage });

const slaCalendarRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/sla/calendars/$key",
  component: function SlaCalendarRoute() {
    const { key } = slaCalendarRoute.useParams();
    return <SlaCalendarPage calendarKey={key} />;
  },
});

const newSlaPolicyRoute = createRoute({ getParentRoute: () => rootRoute, path: "/sla/policies/new", component: NewSlaPolicyPage });

const slaPolicyRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/sla/policies/$key",
  component: function SlaPolicyRoute() {
    const { key } = slaPolicyRoute.useParams();
    return <SlaPolicyPage policyKey={key} />;
  },
});

export const router = createRouter({
  routeTree: rootRoute.addChildren([
    indexRoute,
    workItemsRoute,
    newWorkItemRoute,
    workItemRoute,
    portalRoute,
    portalNewRoute,
    portalRequestRoute,
    portalArticleRoute,
    knowledgeRoute,
    newArticleRoute,
    articleRoute,
    cmdbRoute,
    newCiRoute,
    cmdbImportRoute,
    cmdbIdentificationRoute,
    ciRoute,
    notificationsRoute,
    approvalsRoute,
    changeCalendarRoute,
    quickActionsRoute,
    metadataPackageRoute,
    auditRoute,
    emailIntakeRoute,
    rolesRoute,
    groupsRoute,
    groupRoute,
    newRoleRoute,
    roleRoute,
    roleAssignmentsRoute,
    integrationsRoute,
    integrationClientRoute,
    webhooksRoute,
    webhookRoute,
    dashboardRoute,
    approvalPoliciesRoute,
    newApprovalPolicyRoute,
    approvalPolicyRoute,
    automationRoute,
    newAutomationRuleRoute,
    automationRuleRoute,
    slaRoute,
    newSlaCalendarRoute,
    slaCalendarRoute,
    newSlaPolicyRoute,
    slaPolicyRoute,
  ]),
});

declare module "@tanstack/react-router" {
  interface Register {
    router: typeof router;
  }
}
