using System.Collections.Frozen;
using static Noetrum.Authorization.CorePermissions;
using Scope = Noetrum.Authorization.PermissionScope;

namespace Noetrum.Authorization;

/// <summary>
/// Immutable roles shipped with Noetrum, designed for least privilege. Roles are additive and every
/// person also holds <see cref="SelfService"/>, so other roles don't repeat its grants. To customize
/// a built-in role, clone it into a custom role.
/// </summary>
public static class BuiltInRoles
{
    public static readonly RoleDefinition SelfService = Role(
        "self_service",
        "Self-Service User",
        "Default for every person: raise requests and follow their own tickets.",
        isPrivileged: false,
        new(WorkItemsCreate),
        new(WorkItemsRead, Scope.Own),
        new(WorkItemsComment, Scope.Own),
        new(WorkItemsAttach, Scope.Own),
        new(KnowledgeRead));

    public static readonly RoleDefinition Agent = Role(
        "agent",
        "Agent",
        "Works tickets assigned to them or their groups.",
        isPrivileged: false,
        new(WorkItemsRead, Scope.Assigned),
        new(WorkItemsRead, Scope.Group),
        new(WorkItemsUpdate, Scope.Assigned),
        new(WorkItemsUpdate, Scope.Group),
        new(WorkItemsComment, Scope.Assigned),
        new(WorkItemsAttach, Scope.Assigned),
        new(WorkItemsComment, Scope.Group),
        new(WorkItemsAttach, Scope.Group),
        new(WorkItemsChat, Scope.Assigned),
        new(WorkItemsChat, Scope.Group),
        new(WorkItemsLogTime, Scope.Assigned),
        new(WorkItemsLogTime, Scope.Group),
        new(WorkItemsManageWatchers, Scope.Assigned),
        new(WorkItemsManageWatchers, Scope.Group),
        new(WorkItemsReadInternal, Scope.Assigned),
        new(WorkItemsReadInternal, Scope.Group),
        new(WorkItemsAssign, Scope.Assigned),
        new(WorkItemsEscalate, Scope.Assigned),
        new(WorkItemsEscalate, Scope.Group),
        new(WorkItemsCreateOnBehalf),
        new(PeopleRead),
        new(KnowledgeDraft),
        new(CmdbRead),
        new(CmdbReadHistory),
        new(ReleasesRead));

    public static readonly RoleDefinition TeamLead = Role(
        "team_lead",
        "Team Lead",
        "Agent permissions plus assignment, reporting and bulk updates within their groups.",
        isPrivileged: false,
        [.. Agent.Grants, new PermissionGrant(WorkItemsAssign, Scope.Group), new PermissionGrant(ReportsRead, Scope.Group), new PermissionGrant(WorkItemsApprove), new PermissionGrant(WorkItemsBulkUpdate), new PermissionGrant(WorkItemsRemoveAttachments, Scope.Group)]);

    public static readonly RoleDefinition ServiceDeskManager = Role(
        "service_desk_manager",
        "Service Desk Manager",
        "Oversees all tickets, queues and SLAs, schedules recurring tickets and writes service announcements.",
        isPrivileged: false,
        new(WorkItemsRead, Scope.All),
        new(WorkItemsUpdate, Scope.All),
        new(WorkItemsBulkUpdate),
        new(WorkItemsComment, Scope.All),
        new(WorkItemsAttach, Scope.All),
        new(WorkItemsRemoveAttachments, Scope.All),
        new(WorkItemsChat, Scope.All),
        new(WorkItemsLogTime, Scope.All),
        new(WorkItemsManageWatchers, Scope.All),
        new(WorkItemsReadInternal, Scope.All),
        new(WorkItemsAssign, Scope.All),
        new(WorkItemsEscalate, Scope.All),
        new(WorkItemsCreateOnBehalf),
        new(WorkItemsApprove),
        new(PeopleRead),
        new(ReportsRead, Scope.All),
        new(ReportsShare),
        new(QueuesManage),
        new(SlaManage),
        new(WorkItemsSchedule),
        new(AnnouncementsManage),
        new(KnowledgeDraft),
        new(CmdbRead),
        new(CmdbReadHistory),
        new(LicencesRead),
        new(ContractsRead),
        new(ReleasesRead),
        new(ReleasesManage));

    public static readonly RoleDefinition ChangeApprover = Role(
        "change_approver",
        "Change Approver",
        "Approves or rejects changes they are named on (for example as a CAB member), seeing what each approval is for. Has no other access to ticket data.",
        isPrivileged: false,
        new PermissionGrant(WorkItemsApprove));

    public static readonly RoleDefinition KnowledgeManager = Role(
        "knowledge_manager",
        "Knowledge Manager",
        "Reviews, publishes and retires knowledge articles.",
        isPrivileged: false,
        new(KnowledgeDraft),
        new(KnowledgePublish));

    public static readonly RoleDefinition CatalogManager = Role(
        "catalog_manager",
        "Catalog Manager",
        "Maintains the service catalog: what people can request, the questions asked and which team handles it. Has no access to ticket data.",
        isPrivileged: false,
        new(CatalogManage),
        new(PeopleRead));

    public static readonly RoleDefinition CmdbManager = Role(
        "cmdb_manager",
        "CMDB Manager",
        "Maintains configuration items, their relationships, software licences and contracts, and looks up people (such as owners). Has no access to ticket data.",
        isPrivileged: false,
        new(CmdbRead),
        new(CmdbManage),
        new(CmdbBulkUpdate),
        new(CmdbReadHistory),
        new(LicencesRead),
        new(LicencesManage),
        new(ContractsRead),
        new(ContractsManage),
        new(PeopleRead));

    public static readonly RoleDefinition ConfigurationAdmin = Role(
        "configuration_admin",
        "Configuration Admin",
        "Configures types, forms, rules, SLAs, queues and the service catalog, and looks up people. Has no access to ticket data.",
        isPrivileged: false,
        new(MetadataManage),
        new(RulesManage),
        new(SlaManage),
        new(QueuesManage),
        new(CatalogManage),
        new(PeopleRead));

    public static readonly RoleDefinition ApprovalAdmin = Role(
        "approval_admin",
        "Approval Policy Admin",
        "Manages approval policies: which changes and requests need approval and who approves each stage. Privileged because policies decide who gates them. Has no access to ticket data.",
        isPrivileged: true,
        new(ApprovalsManage),
        new(PeopleRead));

    public static readonly RoleDefinition IntegrationAdmin = Role(
        "integration_admin",
        "Integration Admin",
        "Manages integration clients, API keys and webhooks. Privileged because it can mint credentials.",
        isPrivileged: true,
        new PermissionGrant(IntegrationsManage));

    public static readonly RoleDefinition AutomationAdmin = Role(
        "automation_admin",
        "Automation Admin",
        "Manages automation rules and reads their run log. Privileged because rules change any work item of their type as the system. Has no access to ticket data.",
        isPrivileged: true,
        new(AutomationManage),
        new(PeopleRead));

    public static readonly RoleDefinition SecurityAdmin = Role(
        "security_admin",
        "Security Admin",
        "Manages roles, role assignments, groups and who people report to, and reads the audit log and email intake log, which show ticket field changes and mail senders and subjects. Can't read or change tickets themselves.",
        isPrivileged: true,
        new(RolesRead),
        new(RolesManage),
        new(RolesAssign),
        new(RolesAssignPrivileged),
        new(GroupsManage),
        new(PeopleManage),
        new(PeopleRead),
        new(AuditRead));

    public static readonly RoleDefinition SettingsAdmin = Role(
        "settings_admin",
        "Settings Admin",
        "Changes system settings, such as limits. Privileged because they apply to everyone. Has no access to ticket data.",
        isPrivileged: true,
        new PermissionGrant(SystemManage));

    public static readonly RoleDefinition Auditor = Role(
        "auditor",
        "Auditor",
        "Read-only access to all tickets (with internal notes), configuration items and their history, reports, roles and the audit log.",
        isPrivileged: false,
        new(WorkItemsRead, Scope.All),
        new(WorkItemsReadInternal, Scope.All),
        new(ReportsRead, Scope.All),
        new(RolesRead),
        new(PeopleRead),
        new(CmdbRead),
        new(CmdbReadHistory),
        new(LicencesRead),
        new(ContractsRead),
        new(ReleasesRead),
        new(AuditRead));

    /// <summary>Break-glass role holding every core permission. Keep assignments rare, time-bound and monitored.</summary>
    public static readonly RoleDefinition SystemAdministrator = Role(
        "system_administrator",
        "System Administrator",
        "Break-glass access to everything. Assignments are flagged and alerted.",
        isPrivileged: true,
        [.. new CorePermissions().GetPermissions().Select(p => new PermissionGrant(p.Name, Scope.All))]);

    public static IReadOnlyList<RoleDefinition> All { get; } =
    [
        SelfService,
        Agent,
        TeamLead,
        ServiceDeskManager,
        ChangeApprover,
        KnowledgeManager,
        CatalogManager,
        CmdbManager,
        ConfigurationAdmin,
        ApprovalAdmin,
        IntegrationAdmin,
        AutomationAdmin,
        SecurityAdmin,
        SettingsAdmin,
        Auditor,
        SystemAdministrator,
    ];

    private static readonly FrozenDictionary<string, RoleDefinition> ByKey =
        All.ToFrozenDictionary(r => r.Key, StringComparer.Ordinal);

    public static bool TryGet(string key, out RoleDefinition role) => ByKey.TryGetValue(key, out role!);

    private static RoleDefinition Role(string key, string name, string description, bool isPrivileged, params PermissionGrant[] grants) =>
        new(key, name, description, isPrivileged, IsBuiltIn: true, grants.Distinct().ToArray());
}
