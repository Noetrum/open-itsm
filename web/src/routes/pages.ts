import { lazyRouteComponent } from "@tanstack/react-router";

/** Loads each page's module and checks its export; tests run them all, so a wrong name fails in CI. */
export const pageChecks: (() => Promise<void>)[] = [];

/** Loads `name` from the module on first use, failing loudly (not rendering nothing) if the module lacks it. */
function page<T extends Record<string, unknown>, K extends keyof T & string>(importer: () => Promise<T>, name: K) {
  const load = async () => {
    const module = await importer();
    if (typeof module[name] !== "function") throw new Error(`The page module has no ${name} export.`);
    return module;
  };
  pageChecks.push(async () => void (await load()));
  return lazyRouteComponent(load, name);
}

// Pages load on first visit, so the first screen doesn't wait for every admin page.
export const AutomationRulePage = page(() => import("./AutomationRulePage"), "AutomationRulePage");
export const NewAutomationRulePage = page(() => import("./AutomationRulePage"), "NewAutomationRulePage");
export const AutomationRulesPage = page(() => import("./AutomationRulesPage"), "AutomationRulesPage");
export const NewWorkItemPage = page(() => import("./NewWorkItemPage"), "NewWorkItemPage");
export const ApprovalPoliciesPage = page(() => import("./ApprovalPoliciesPage"), "ApprovalPoliciesPage");
export const ApprovalPolicyPage = page(() => import("./ApprovalPoliciesPage"), "ApprovalPolicyPage");
export const NewApprovalPolicyPage = page(() => import("./ApprovalPoliciesPage"), "NewApprovalPolicyPage");
export const ApprovalsPage = page(() => import("./ApprovalsPage"), "ApprovalsPage");
export const CatalogItemPage = page(() => import("./CatalogItemsPage"), "CatalogItemPage");
export const CatalogItemsPage = page(() => import("./CatalogItemsPage"), "CatalogItemsPage");
export const NewCatalogItemPage = page(() => import("./CatalogItemsPage"), "NewCatalogItemPage");
export const CatalogRequestPage = page(() => import("./CatalogRequestPage"), "CatalogRequestPage");
export const ReleasesPage = page(() => import("./ReleasePages"), "ReleasesPage");
export const NewReleasePage = page(() => import("./ReleasePages"), "NewReleasePage");
export const ReleasePage = page(() => import("./ReleasePages"), "ReleasePage");
export const ChatsPage = page(() => import("./ChatsPage"), "ChatsPage");
export const ChangeCalendarPage = page(() => import("./ChangeCalendarPage"), "ChangeCalendarPage");
export const AuditLogPage = page(() => import("./AuditLogPage"), "AuditLogPage");
export const EmailIntakePage = page(() => import("./EmailIntakePage"), "EmailIntakePage");
export const GroupPage = page(() => import("./GroupsPage"), "GroupPage");
export const GroupsPage = page(() => import("./GroupsPage"), "GroupsPage");
export const RoleAssignmentsPage = page(() => import("./RoleAssignmentsPage"), "RoleAssignmentsPage");
export const NewRolePage = page(() => import("./RolesPage"), "NewRolePage");
export const RolePage = page(() => import("./RolesPage"), "RolePage");
export const RolesPage = page(() => import("./RolesPage"), "RolesPage");
export const IntegrationClientPage = page(() => import("./IntegrationClientPage"), "IntegrationClientPage");
export const IntegrationsPage = page(() => import("./IntegrationsPage"), "IntegrationsPage");
export const WebhookPage = page(() => import("./WebhooksPage"), "WebhookPage");
export const WebhooksPage = page(() => import("./WebhooksPage"), "WebhooksPage");
export const MetadataPackagePage = page(() => import("./MetadataPackagePage"), "MetadataPackagePage");
export const CommandsPage = page(() => import("./CommandsPage"), "CommandsPage");
export const DashboardPage = page(() => import("./DashboardPage"), "DashboardPage");
export const CmdbIdentificationPage = page(() => import("./CmdbIdentificationPage"), "CmdbIdentificationPage");
export const CmdbPrecedencePage = page(() => import("./CmdbPrecedencePage"), "CmdbPrecedencePage");
export const CmdbImportPage = page(() => import("./CmdbImportPage"), "CmdbImportPage");
export const SoftwarePage = page(() => import("./SoftwarePage"), "SoftwarePage");
export const SoftwareListPage = page(() => import("./SoftwarePage"), "SoftwareListPage");
export const LicencesPage = page(() => import("./LicencePages"), "LicencesPage");
export const LicencePage = page(() => import("./LicencePages"), "LicencePage");
export const NewLicencePage = page(() => import("./LicencePages"), "NewLicencePage");
export const ContractsPage = page(() => import("./ContractPages"), "ContractsPage");
export const ContractPage = page(() => import("./ContractPages"), "ContractPage");
export const NewContractPage = page(() => import("./ContractPages"), "NewContractPage");
export const SuppliersPage = page(() => import("./SuppliersPage"), "SuppliersPage");
export const CiImpactPage = page(() => import("./ImpactPage"), "CiImpactPage");
export const WorkItemImpactPage = page(() => import("./ImpactPage"), "WorkItemImpactPage");
export const CiPage = page(() => import("./CmdbPage"), "CiPage");
export const CmdbPage = page(() => import("./CmdbPage"), "CmdbPage");
export const NewCiPage = page(() => import("./CmdbPage"), "NewCiPage");
export const ArticlePage = page(() => import("./KnowledgePage"), "ArticlePage");
export const KnowledgePage = page(() => import("./KnowledgePage"), "KnowledgePage");
export const NewArticlePage = page(() => import("./KnowledgePage"), "NewArticlePage");
export const NotificationsPage = page(() => import("./NotificationsPage"), "NotificationsPage");
export const PeoplePage = page(() => import("./PeoplePage"), "PeoplePage");
export const PersonPage = page(() => import("./PeoplePage"), "PersonPage");
export const PortalArticlePage = page(() => import("./PortalArticlePage"), "PortalArticlePage");
export const PortalPage = page(() => import("./PortalPage"), "PortalPage");
export const ListColumnsPage = page(() => import("./ListColumnsPage"), "ListColumnsPage");
export const RecurringTicketsPage = page(() => import("./RecurringTicketsPage"), "RecurringTicketsPage");
export const NewRecurringTicketPage = page(() => import("./RecurringTicketPage"), "NewRecurringTicketPage");
export const RecurringTicketPage = page(() => import("./RecurringTicketPage"), "RecurringTicketPage");
export const AnnouncementsPage = page(() => import("./AnnouncementsPage"), "AnnouncementsPage");
export const AutomaticAssignmentPage = page(() => import("./AutomaticAssignmentPage"), "AutomaticAssignmentPage");
export const ReportsPage = page(() => import("./ReportsPage"), "ReportsPage");
export const NewReportPage = page(() => import("./ReportPage"), "NewReportPage");
export const ReportPage = page(() => import("./ReportPage"), "ReportPage");
export const NewDashboardPage = page(() => import("./SavedDashboardPage"), "NewDashboardPage");
export const SavedDashboardPage = page(() => import("./SavedDashboardPage"), "SavedDashboardPage");
export const SettingsPage = page(() => import("./SettingsPage"), "SettingsPage");
export const NewSlaCalendarPage = page(() => import("./SlaCalendarPage"), "NewSlaCalendarPage");
export const SlaCalendarPage = page(() => import("./SlaCalendarPage"), "SlaCalendarPage");
export const SlaPage = page(() => import("./SlaPage"), "SlaPage");
export const NewSlaPolicyPage = page(() => import("./SlaPolicyPage"), "NewSlaPolicyPage");
export const SlaPolicyPage = page(() => import("./SlaPolicyPage"), "SlaPolicyPage");
export const NewTypePage = page(() => import("./TypePage"), "NewTypePage");
export const TypePage = page(() => import("./TypePage"), "TypePage");
export const TypesPage = page(() => import("./TypesPage"), "TypesPage");
export const NewValueListPage = page(() => import("./ValueListsPage"), "NewValueListPage");
export const ValueListPage = page(() => import("./ValueListsPage"), "ValueListPage");
export const ValueListsPage = page(() => import("./ValueListsPage"), "ValueListsPage");
export const WorkItemPage = page(() => import("./WorkItemPage"), "WorkItemPage");
export const WorkItemsPage = page(() => import("./WorkItemsPage"), "WorkItemsPage");
