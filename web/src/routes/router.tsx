import { createRootRoute, createRoute, createRouter, redirect } from "@tanstack/react-router";
import {
  AutomationRulePage,
  NewAutomationRulePage,
  AutomationRulesPage,
  NewWorkItemPage,
  ApprovalPoliciesPage,
  ApprovalPolicyPage,
  NewApprovalPolicyPage,
  ApprovalsPage,
  CatalogItemPage,
  CatalogItemsPage,
  NewCatalogItemPage,
  CatalogRequestPage,
  ChangeCalendarPage,
  ChatsPage,
  NewReleasePage,
  ReleasePage,
  ReleasesPage,
  AuditLogPage,
  EmailIntakePage,
  GroupPage,
  GroupsPage,
  RoleAssignmentsPage,
  NewRolePage,
  RolePage,
  RolesPage,
  IntegrationClientPage,
  IntegrationsPage,
  WebhookPage,
  WebhooksPage,
  MetadataPackagePage,
  CommandsPage,
  DashboardPage,
  CmdbIdentificationPage,
  CmdbPrecedencePage,
  CmdbImportPage,
  CiImpactPage,
  CiPage,
  ContractPage,
  ContractsPage,
  NewContractPage,
  SuppliersPage,
  LicencePage,
  LicencesPage,
  NewLicencePage,
  CmdbPage,
  SoftwareListPage,
  SoftwarePage,
  NewCiPage,
  ArticlePage,
  KnowledgePage,
  NewArticlePage,
  NotificationsPage,
  PeoplePage,
  PersonPage,
  PortalArticlePage,
  PortalPage,
  ListColumnsPage,
  SettingsPage,
  AnnouncementsPage,
  NewDashboardPage,
  NewRecurringTicketPage,
  NewReportPage,
  RecurringTicketPage,
  RecurringTicketsPage,
  ReportPage,
  ReportsPage,
  ReportTransferPage,
  SavedDashboardPage,
  AutomaticAssignmentPage,
  NewSlaCalendarPage,
  SlaCalendarPage,
  SlaPage,
  NewSlaPolicyPage,
  SlaPolicyPage,
  NewTypePage,
  TypePage,
  TypesPage,
  NewValueListPage,
  ValueListPage,
  ValueListsPage,
  WorkItemImpactPage,
  WorkItemPage,
  WorkItemsPage,
} from "./pages";
import { ErrorPage, NotFoundPage } from "./ErrorPage";
import { HomeRedirect } from "./HomeRedirect";
import { PagePending } from "./PagePending";
import { RootLayout } from "./RootLayout";
import { readCiListSearch } from "@/cmdb/ciListSearch";
import { readListSearch } from "@/workItems/listSearch";


const rootRoute = createRootRoute({ component: RootLayout });

// Staff land on the console and everyone else on the portal; that needs the caller's permissions, so it's a component.
const indexRoute = createRoute({ getParentRoute: () => rootRoute, path: "/", component: HomeRedirect });

const workItemsRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/work-items",
  validateSearch: readListSearch,
  // Fetches the page's code while the route loads, rather than after it renders.
  loader: () => WorkItemsPage.preload?.(),
  component: function WorkItemsRoute() {
    const navigate = workItemsRoute.useNavigate();
    // Replaces the address, so Back leaves the list rather than undoing filters one by one.
    return <WorkItemsPage search={workItemsRoute.useSearch()} onSearchChange={(search) => void navigate({ search, replace: true, resetScroll: false })} />;
  },
});

const typeKeyPattern = /^[a-z][a-z0-9_]{0,63}$/;

const newWorkItemRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/work-items/new",
  validateSearch: (search: Record<string, unknown>): { type: string } => ({
    type: typeof search.type === "string" && typeKeyPattern.test(search.type) ? search.type : "incident",
  }),
  // Fetches the page's code while the route loads, rather than after it renders.
  loader: () => NewWorkItemPage.preload?.(),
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
  // Fetches the page's code while the route loads, rather than after it renders.
  loader: () => WorkItemPage.preload?.(),
  component: function WorkItemRoute() {
    const { id } = workItemRoute.useParams();
    return <WorkItemPage id={id} />;
  },
});

const workItemImpactRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/work-items/$id/impact",
  beforeLoad: ({ params }) => {
    if (!uuidPattern.test(params.id)) throw redirect({ to: "/work-items" });
  },
  loader: () => WorkItemImpactPage.preload?.(),
  component: function WorkItemImpactRoute() {
    const { id } = workItemImpactRoute.useParams();
    return <WorkItemImpactPage key={id} id={id} />;
  },
});

const portalRoute = createRoute({ getParentRoute: () => rootRoute, path: "/portal", component: PortalPage });

const portalNewRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/portal/new",
  validateSearch: (search: Record<string, unknown>): { type: string } => ({
    type: typeof search.type === "string" && typeKeyPattern.test(search.type) ? search.type : "incident",
  }),
  // Fetches the page's code while the route loads, rather than after it renders.
  loader: () => NewWorkItemPage.preload?.(),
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
  // Fetches the page's code while the route loads, rather than after it renders.
  loader: () => WorkItemPage.preload?.(),
  component: function PortalRequestRoute() {
    const { id } = portalRequestRoute.useParams();
    return <WorkItemPage id={id} portal />;
  },
});

const portalCatalogRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/portal/catalog/$key",
  beforeLoad: ({ params }) => {
    if (!typeKeyPattern.test(params.key)) throw redirect({ to: "/portal" });
  },
  // Fetches the page's code while the route loads, rather than after it renders.
  loader: () => CatalogRequestPage.preload?.(),
  component: function PortalCatalogRoute() {
    const { key } = portalCatalogRoute.useParams();
    return <CatalogRequestPage key={key} itemKey={key} />;
  },
});

const portalArticleRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/portal/articles/$id",
  beforeLoad: ({ params }) => {
    if (!uuidPattern.test(params.id)) throw redirect({ to: "/portal" });
  },
  // Fetches the page's code while the route loads, rather than after it renders.
  loader: () => PortalArticlePage.preload?.(),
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
  // Fetches the page's code while the route loads, rather than after it renders.
  loader: () => ArticlePage.preload?.(),
  component: function ArticleRoute() {
    const { id } = articleRoute.useParams();
    return <ArticlePage id={id} />;
  },
});

const cmdbRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/cmdb",
  validateSearch: readCiListSearch,
  loader: () => CmdbPage.preload?.(),
  component: function CmdbRoute() {
    const navigate = cmdbRoute.useNavigate();
    return <CmdbPage search={cmdbRoute.useSearch()} onSearchChange={(search) => void navigate({ search, replace: true, resetScroll: false })} />;
  },
});

const newCiRoute = createRoute({ getParentRoute: () => rootRoute, path: "/cmdb/new", component: NewCiPage });

const cmdbImportRoute = createRoute({ getParentRoute: () => rootRoute, path: "/cmdb/import", component: CmdbImportPage });
const cmdbIdentificationRoute = createRoute({ getParentRoute: () => rootRoute, path: "/cmdb/identification", component: CmdbIdentificationPage });
const cmdbPrecedenceRoute = createRoute({ getParentRoute: () => rootRoute, path: "/cmdb/precedence", component: CmdbPrecedencePage });

const softwareListRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/cmdb/software",
  validateSearch: (search: Record<string, unknown>): { q?: string } => (typeof search.q === "string" && search.q !== "" ? { q: search.q.slice(0, 200) } : {}),
  loader: () => SoftwareListPage.preload?.(),
  component: function SoftwareListRoute() {
    const navigate = softwareListRoute.useNavigate();
    return <SoftwareListPage q={softwareListRoute.useSearch().q ?? ""} onSearch={(q) => void navigate({ search: q ? { q } : {}, replace: true, resetScroll: false })} />;
  },
});

const licencesRoute = createRoute({ getParentRoute: () => rootRoute, path: "/cmdb/licences", component: LicencesPage });
const newLicenceRoute = createRoute({ getParentRoute: () => rootRoute, path: "/cmdb/licences/new", component: NewLicencePage });

const licenceRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/cmdb/licences/$id",
  beforeLoad: ({ params }) => {
    if (!uuidPattern.test(params.id)) throw redirect({ to: "/cmdb/licences" });
  },
  loader: () => LicencePage.preload?.(),
  component: function LicenceRoute() {
    const { id } = licenceRoute.useParams();
    return <LicencePage key={id} id={id} />;
  },
});

const contractsRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/cmdb/contracts",
  validateSearch: (search: Record<string, unknown>): { supplier?: string } => (typeof search.supplier === "string" && uuidPattern.test(search.supplier) ? { supplier: search.supplier } : {}),
  loader: () => ContractsPage.preload?.(),
  component: function ContractsRoute() {
    const navigate = contractsRoute.useNavigate();
    return <ContractsPage supplier={contractsRoute.useSearch().supplier} onSupplierChange={(supplier) => void navigate({ search: supplier ? { supplier } : {}, replace: true, resetScroll: false })} />;
  },
});
const newContractRoute = createRoute({ getParentRoute: () => rootRoute, path: "/cmdb/contracts/new", component: NewContractPage });
const suppliersRoute = createRoute({ getParentRoute: () => rootRoute, path: "/cmdb/suppliers", component: SuppliersPage });

const contractRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/cmdb/contracts/$id",
  beforeLoad: ({ params }) => {
    if (!uuidPattern.test(params.id)) throw redirect({ to: "/cmdb/contracts" });
  },
  loader: () => ContractPage.preload?.(),
  component: function ContractRoute() {
    const { id } = contractRoute.useParams();
    return <ContractPage key={id} id={id} />;
  },
});

const softwareRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/cmdb/software/$id",
  beforeLoad: ({ params }) => {
    if (!uuidPattern.test(params.id)) throw redirect({ to: "/cmdb/software" });
  },
  loader: () => SoftwarePage.preload?.(),
  component: function SoftwareRoute() {
    const { id } = softwareRoute.useParams();
    return <SoftwarePage key={id} id={id} />;
  },
});

const ciRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/cmdb/$id",
  beforeLoad: ({ params }) => {
    if (!uuidPattern.test(params.id)) throw redirect({ to: "/cmdb" });
  },
  // Fetches the page's code while the route loads, rather than after it renders.
  loader: () => CiPage.preload?.(),
  component: function CiRoute() {
    const { id } = ciRoute.useParams();
    return <CiPage id={id} />;
  },
});

const ciImpactRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/cmdb/$id/impact",
  beforeLoad: ({ params }) => {
    if (!uuidPattern.test(params.id)) throw redirect({ to: "/cmdb" });
  },
  loader: () => CiImpactPage.preload?.(),
  component: function CiImpactRoute() {
    const { id } = ciImpactRoute.useParams();
    return <CiImpactPage key={id} id={id} />;
  },
});

const notificationsRoute = createRoute({ getParentRoute: () => rootRoute, path: "/notifications", component: NotificationsPage });

const approvalsRoute = createRoute({ getParentRoute: () => rootRoute, path: "/approvals", component: ApprovalsPage });

const dashboardRoute = createRoute({ getParentRoute: () => rootRoute, path: "/dashboard", component: DashboardPage });

const commandsRoute = createRoute({ getParentRoute: () => rootRoute, path: "/commands", component: CommandsPage });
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
  // Fetches the page's code while the route loads, rather than after it renders.
  loader: () => GroupPage.preload?.(),
  component: function GroupRoute() {
    const { id } = groupRoute.useParams();
    return <GroupPage key={id} id={id} />;
  },
});

const peopleRoute = createRoute({ getParentRoute: () => rootRoute, path: "/people", component: PeoplePage });

const personRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/people/$id",
  beforeLoad: ({ params }) => {
    if (!uuidPattern.test(params.id)) throw redirect({ to: "/people" });
  },
  // Fetches the page's code while the route loads, rather than after it renders.
  loader: () => PersonPage.preload?.(),
  component: function PersonRoute() {
    const { id } = personRoute.useParams();
    return <PersonPage key={id} id={id} />;
  },
});

const newRoleRoute = createRoute({ getParentRoute: () => rootRoute, path: "/new-role", component: NewRolePage });

const roleRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/roles/$key",
  // Fetches the page's code while the route loads, rather than after it renders.
  loader: () => RolePage.preload?.(),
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
  // Fetches the page's code while the route loads, rather than after it renders.
  loader: () => RoleAssignmentsPage.preload?.(),
  component: function RoleAssignmentsRoute() {
    const { role } = roleAssignmentsRoute.useSearch();
    return <RoleAssignmentsPage key={role ?? ""} role={role} />;
  },
});

const integrationsRoute = createRoute({ getParentRoute: () => rootRoute, path: "/integrations", component: IntegrationsPage });

const integrationClientRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/integrations/clients/$clientId",
  // Fetches the page's code while the route loads, rather than after it renders.
  loader: () => IntegrationClientPage.preload?.(),
  component: function IntegrationClientRoute() {
    const { clientId } = integrationClientRoute.useParams();
    return <IntegrationClientPage key={clientId} clientId={clientId} />;
  },
});

const webhooksRoute = createRoute({ getParentRoute: () => rootRoute, path: "/integrations/webhooks", component: WebhooksPage });

const webhookRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/integrations/webhooks/$id",
  // Fetches the page's code while the route loads, rather than after it renders.
  loader: () => WebhookPage.preload?.(),
  component: function WebhookRoute() {
    const { id } = webhookRoute.useParams();
    return <WebhookPage key={id} id={id} />;
  },
});

const changeCalendarRoute = createRoute({ getParentRoute: () => rootRoute, path: "/change-calendar", component: ChangeCalendarPage });

const chatsRoute = createRoute({ getParentRoute: () => rootRoute, path: "/chats", component: ChatsPage });
const releasesRoute = createRoute({ getParentRoute: () => rootRoute, path: "/releases", component: ReleasesPage });
const newReleaseRoute = createRoute({ getParentRoute: () => rootRoute, path: "/releases/new", component: NewReleasePage });

const releaseRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/releases/$id",
  beforeLoad: ({ params }) => {
    if (!uuidPattern.test(params.id)) throw redirect({ to: "/releases" });
  },
  loader: () => ReleasePage.preload?.(),
  component: function ReleaseRoute() {
    const { id } = releaseRoute.useParams();
    return <ReleasePage key={id} id={id} />;
  },
});

const approvalPoliciesRoute = createRoute({ getParentRoute: () => rootRoute, path: "/approval-policies", component: ApprovalPoliciesPage });

const newApprovalPolicyRoute = createRoute({ getParentRoute: () => rootRoute, path: "/approval-policies/new", component: NewApprovalPolicyPage });

const approvalPolicyRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/approval-policies/$key",
  // Fetches the page's code while the route loads, rather than after it renders.
  loader: () => ApprovalPolicyPage.preload?.(),
  component: function ApprovalPolicyRoute() {
    const { key } = approvalPolicyRoute.useParams();
    return <ApprovalPolicyPage policyKey={key} />;
  },
});

const catalogItemsRoute = createRoute({ getParentRoute: () => rootRoute, path: "/catalog-items", component: CatalogItemsPage });

const newCatalogItemRoute = createRoute({ getParentRoute: () => rootRoute, path: "/catalog-items/new", component: NewCatalogItemPage });

const catalogItemRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/catalog-items/$key",
  // Fetches the page's code while the route loads, rather than after it renders.
  loader: () => CatalogItemPage.preload?.(),
  component: function CatalogItemRoute() {
    const { key } = catalogItemRoute.useParams();
    return <CatalogItemPage itemKey={key} />;
  },
});

const automationRoute = createRoute({ getParentRoute: () => rootRoute, path: "/automation", component: AutomationRulesPage });

const newAutomationRuleRoute = createRoute({ getParentRoute: () => rootRoute, path: "/automation/new", component: NewAutomationRulePage });

const automationRuleRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/automation/$key",
  // Fetches the page's code while the route loads, rather than after it renders.
  loader: () => AutomationRulePage.preload?.(),
  component: function AutomationRuleRoute() {
    const { key } = automationRuleRoute.useParams();
    return <AutomationRulePage ruleKey={key} />;
  },
});

const announcementsRoute = createRoute({ getParentRoute: () => rootRoute, path: "/announcements", component: AnnouncementsPage });

const recurringTicketsRoute = createRoute({ getParentRoute: () => rootRoute, path: "/recurring-tickets", component: RecurringTicketsPage });

const newRecurringTicketRoute = createRoute({ getParentRoute: () => rootRoute, path: "/recurring-tickets/new", component: NewRecurringTicketPage });

const recurringTicketRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/recurring-tickets/$id",
  // Fetches the page's code while the route loads, rather than after it renders.
  loader: () => RecurringTicketPage.preload?.(),
  component: function RecurringTicketRoute() {
    const { id } = recurringTicketRoute.useParams();
    return <RecurringTicketPage id={id} />;
  },
});

const automaticAssignmentRoute = createRoute({ getParentRoute: () => rootRoute, path: "/automatic-assignment", component: AutomaticAssignmentPage });

const reportsRoute = createRoute({ getParentRoute: () => rootRoute, path: "/reports", component: ReportsPage });

const reportTransferRoute = createRoute({ getParentRoute: () => rootRoute, path: "/reports/transfer", component: ReportTransferPage });

const newReportRoute = createRoute({ getParentRoute: () => rootRoute, path: "/reports/new", component: NewReportPage });

const reportRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/reports/$id",
  // Fetches the page's code while the route loads, rather than after it renders.
  loader: () => ReportPage.preload?.(),
  component: function ReportRoute() {
    const { id } = reportRoute.useParams();
    return <ReportPage key={id} id={id} />;
  },
});

const newDashboardRoute = createRoute({ getParentRoute: () => rootRoute, path: "/dashboards/new", component: NewDashboardPage });

const savedDashboardRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/dashboards/$id",
  // Fetches the page's code while the route loads, rather than after it renders.
  loader: () => SavedDashboardPage.preload?.(),
  component: function SavedDashboardRoute() {
    const { id } = savedDashboardRoute.useParams();
    return <SavedDashboardPage key={id} id={id} />;
  },
});

const settingsRoute = createRoute({ getParentRoute: () => rootRoute, path: "/settings", component: SettingsPage });

const slaRoute = createRoute({ getParentRoute: () => rootRoute, path: "/sla", component: SlaPage });

const newSlaCalendarRoute = createRoute({ getParentRoute: () => rootRoute, path: "/sla/calendars/new", component: NewSlaCalendarPage });

const slaCalendarRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/sla/calendars/$key",
  // Fetches the page's code while the route loads, rather than after it renders.
  loader: () => SlaCalendarPage.preload?.(),
  component: function SlaCalendarRoute() {
    const { key } = slaCalendarRoute.useParams();
    return <SlaCalendarPage calendarKey={key} />;
  },
});

const newSlaPolicyRoute = createRoute({ getParentRoute: () => rootRoute, path: "/sla/policies/new", component: NewSlaPolicyPage });

const slaPolicyRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/sla/policies/$key",
  // Fetches the page's code while the route loads, rather than after it renders.
  loader: () => SlaPolicyPage.preload?.(),
  component: function SlaPolicyRoute() {
    const { key } = slaPolicyRoute.useParams();
    return <SlaPolicyPage policyKey={key} />;
  },
});

const typesRoute = createRoute({ getParentRoute: () => rootRoute, path: "/types", component: TypesPage });

const newTypeRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/types/new",
  validateSearch: (search: Record<string, unknown>): { parent?: string } =>
    typeof search.parent === "string" && typeKeyPattern.test(search.parent) ? { parent: search.parent } : {},
  // Fetches the page's code while the route loads, rather than after it renders.
  loader: () => NewTypePage.preload?.(),
  component: function NewTypeRoute() {
    const { parent } = newTypeRoute.useSearch();
    return <NewTypePage parentKey={parent} />;
  },
});

const typeRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/types/$key",
  // Fetches the page's code while the route loads, rather than after it renders.
  loader: () => TypePage.preload?.(),
  component: function TypeRoute() {
    const { key } = typeRoute.useParams();
    return <TypePage key={key} typeKey={key} />;
  },
});

const listColumnsRoute = createRoute({ getParentRoute: () => rootRoute, path: "/list-columns", component: ListColumnsPage });

const valueListsRoute = createRoute({ getParentRoute: () => rootRoute, path: "/lists", component: ValueListsPage });

const newValueListRoute = createRoute({ getParentRoute: () => rootRoute, path: "/lists/new", component: NewValueListPage });

const valueListRoute = createRoute({
  getParentRoute: () => rootRoute,
  path: "/lists/$key",
  // Fetches the page's code while the route loads, rather than after it renders.
  loader: () => ValueListPage.preload?.(),
  component: function ValueListRoute() {
    const { key } = valueListRoute.useParams();
    return <ValueListPage key={key} listKey={key} />;
  },
});

export const router = createRouter({
  defaultPendingComponent: PagePending,
  defaultErrorComponent: ErrorPage,
  defaultNotFoundComponent: NotFoundPage,
  routeTree: rootRoute.addChildren([
    indexRoute,
    workItemsRoute,
    newWorkItemRoute,
    workItemRoute,
    workItemImpactRoute,
    portalRoute,
    portalNewRoute,
    portalRequestRoute,
    portalCatalogRoute,
    portalArticleRoute,
    knowledgeRoute,
    newArticleRoute,
    articleRoute,
    cmdbRoute,
    contractsRoute,
    newContractRoute,
    contractRoute,
    suppliersRoute,
    licencesRoute,
    newLicenceRoute,
    licenceRoute,
    ciImpactRoute,
    newCiRoute,
    cmdbImportRoute,
    cmdbIdentificationRoute,
    cmdbPrecedenceRoute,
    softwareListRoute,
    softwareRoute,
    ciRoute,
    notificationsRoute,
    approvalsRoute,
    changeCalendarRoute,
    chatsRoute,
    releasesRoute,
    newReleaseRoute,
    releaseRoute,
    commandsRoute,
    metadataPackageRoute,
    auditRoute,
    emailIntakeRoute,
    rolesRoute,
    groupsRoute,
    groupRoute,
    peopleRoute,
    personRoute,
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
    catalogItemsRoute,
    newCatalogItemRoute,
    catalogItemRoute,
    automationRoute,
    newAutomationRuleRoute,
    automationRuleRoute,
    typesRoute,
    newTypeRoute,
    typeRoute,
    listColumnsRoute,
    valueListsRoute,
    newValueListRoute,
    valueListRoute,
    settingsRoute,
  announcementsRoute,
  recurringTicketsRoute,
  newRecurringTicketRoute,
  reportsRoute,
  newReportRoute,
  reportTransferRoute,
  reportRoute,
  newDashboardRoute,
  savedDashboardRoute,
  recurringTicketRoute,
  automaticAssignmentRoute,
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
