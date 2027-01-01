namespace Noetrum.Authorization;

/// <summary>
/// Permissions referenced by the built-in roles. Modules may publish additional permissions
/// through their own <see cref="IPermissionSource"/>; those are never granted by built-in roles
/// unless added here.
/// </summary>
public sealed class CorePermissions : IPermissionSource
{
    public const string WorkItemsRead = "workitems.read";
    public const string WorkItemsCreate = "workitems.create";
    public const string WorkItemsCreateOnBehalf = "workitems.create_on_behalf";
    public const string WorkItemsUpdate = "workitems.update";
    public const string WorkItemsBulkUpdate = "workitems.bulk_update";
    public const string WorkItemsUndoAny = "workitems.undo_any";
    public const string WorkItemsComment = "workitems.comment";
    public const string WorkItemsAttach = "workitems.attach";
    public const string WorkItemsRemoveAttachments = "workitems.remove_attachments";
    public const string WorkItemsChat = "workitems.chat";
    public const string WorkItemsLogTime = "workitems.log_time";
    public const string WorkItemsManageWatchers = "workitems.manage_watchers";
    public const string WorkItemsReadInternal = "workitems.read_internal";
    public const string WorkItemsAssign = "workitems.assign";
    public const string WorkItemsDelete = "workitems.delete";
    public const string WorkItemsApprove = "workitems.approve";
    public const string WorkItemsSchedule = "workitems.schedule";
    public const string WorkItemsEscalate = "workitems.escalate";
    public const string ApprovalsManage = "approvals.manage";

    public const string ReleasesRead = "releases.read";
    public const string ReleasesManage = "releases.manage";

    public const string CatalogManage = "catalog.manage";

    public const string KnowledgeRead = "kb.read";
    public const string KnowledgeDraft = "kb.draft";
    public const string KnowledgePublish = "kb.publish";

    public const string CmdbRead = "cmdb.read";
    public const string CmdbManage = "cmdb.manage";
    public const string CmdbBulkUpdate = "cmdb.bulk_update";
    public const string CmdbUndoAny = "cmdb.undo_any";
    public const string CmdbReadHistory = "cmdb.read_history";
    public const string CmdbDiscover = "cmdb.discover";
    public const string LicencesRead = "licences.read";
    public const string LicencesManage = "licences.manage";
    public const string ContractsRead = "contracts.read";
    public const string ContractsManage = "contracts.manage";
    public const string AgentsEnrol = "agents.enrol";

    public const string PeopleRead = "people.read";
    public const string PeopleManage = "people.manage";
    public const string GroupsManage = "groups.manage";

    public const string ReportsRead = "reports.read";
    public const string ReportsShare = "reports.share";

    public const string MetadataManage = "metadata.manage";
    public const string RulesManage = "rules.manage";
    public const string AutomationManage = "automation.manage";
    public const string SlaManage = "sla.manage";
    public const string QueuesManage = "queues.manage";

    public const string IntegrationsManage = "integrations.manage";
    public const string EventsRead = "events.read";
    public const string EscalationsDeliver = "escalations.deliver";

    public const string RolesRead = "roles.read";
    public const string RolesManage = "roles.manage";
    public const string RolesAssign = "roles.assign";
    public const string RolesAssignPrivileged = "roles.assign_privileged";

    public const string AnnouncementsManage = "announcements.manage";

    public const string AuditRead = "audit.read";
    public const string SystemManage = "system.manage";

    public IEnumerable<PermissionDefinition> GetPermissions() =>
    [
        new(WorkItemsRead, "View work items (incidents, requests, changes, tasks).", IsScoped: true),
        new(WorkItemsCreate, "Create work items with yourself as the requester.", IsScoped: false),
        new(WorkItemsCreateOnBehalf, "Create work items for another requester.", IsScoped: false),
        new(WorkItemsUpdate, "Edit work items.", IsScoped: true),
        new(WorkItemsBulkUpdate, "Set fields on many work items at once, without a command. Changes only items that workitems.update covers.", IsScoped: false),
        new(WorkItemsUndoAny, "Undo other people's bulk updates of work items, not only your own. Also needs workitems.bulk_update, and changes only items that workitems.update covers.", IsScoped: false),
        new(WorkItemsComment, "Add notes to work items. Internal notes also need workitems.read_internal.", IsScoped: true),
        new(WorkItemsAttach, "Add files to work items, and remove your own. Internal files also need workitems.read_internal.", IsScoped: true),
        new(WorkItemsRemoveAttachments, "Remove files other people added to work items.", IsScoped: true),
        new(WorkItemsChat, "Answer live chats that requesters start on their work items. Also needs workitems.comment.", IsScoped: true),
        new(WorkItemsLogTime, "Log time you spent on work items, and remove your own entries. Seeing the time also needs workitems.read_internal.", IsScoped: true),
        new(WorkItemsManageWatchers, "Choose who else follows a work item and hears about it. Only people who can open it themselves can be added.", IsScoped: true),
        new(WorkItemsReadInternal, "See internal notes and the full change history of work items. Requesters see only public notes and status changes.", IsScoped: true),
        new(WorkItemsAssign, "Assign work items to people and groups.", IsScoped: true),
        new(WorkItemsDelete, "Delete work items.", IsScoped: true),
        new(WorkItemsApprove, "Approve or reject work items (such as changes) when named as an approver, and see what is being approved.", IsScoped: false),
        new(WorkItemsEscalate, "Send work items to another team's tracker, such as Jira, choosing the text that is sent.", IsScoped: true),
        new(WorkItemsSchedule, "See and manage the work items created on a schedule. Only ones you could create yourself can be scheduled.", IsScoped: false),
        new(ApprovalsManage, "Manage approval policies: which changes and requests need approval, and the approval stages. Privileged because policies decide who gates them.", IsScoped: false, IsPrivileged: true),

        new(ReleasesRead, "See releases: their plan, state, and those of their changes you can open.", IsScoped: false),
        new(ReleasesManage, "Create, change and delete releases, and choose which of the changes you can open go in them. Also needs releases.read.", IsScoped: false),
        new(CatalogManage, "Manage service catalog items: what people can request, the questions asked and who handles it. Removing an item's approval also needs approvals.manage.", IsScoped: false),

        new(KnowledgeRead, "Read published knowledge articles.", IsScoped: false),
        new(KnowledgeDraft, "Write and edit draft knowledge articles.", IsScoped: false),
        new(KnowledgePublish, "Publish and retire knowledge articles.", IsScoped: false),

        new(CmdbRead, "View configuration items, their relationships and the work items they're linked to.", IsScoped: false),
        new(CmdbManage, "Create, edit, retire and relate configuration items.", IsScoped: false),
        new(CmdbBulkUpdate, "Set fields on many configuration items at once, without a command. Also needs cmdb.manage.", IsScoped: false),
        new(CmdbUndoAny, "Undo other people's bulk updates of configuration items, not only your own. Also needs cmdb.bulk_update.", IsScoped: false),
        new(CmdbReadHistory, "See who changed which fields of a configuration item, with the old and new values. Also needs cmdb.read.", IsScoped: false),
        new(CmdbDiscover, "Integrations only: report discovered devices, the software on them, and which of them are gone. Gives no access to other configuration items.", IsScoped: false),
        new(LicencesRead, "See software licences, their purchases, and how many devices use them.", IsScoped: false),
        new(LicencesManage, "Record, change and delete software licences and their purchases. Also needs licences.read.", IsScoped: false),
        new(ContractsRead, "See suppliers, and contracts and orders with their amounts.", IsScoped: false),
        new(ContractsManage, "Record, change and delete suppliers, contracts and orders. Also needs contracts.read.", IsScoped: false),
        new(AgentsEnrol, "Integrations only: enrol device agents, each with a key that reports only its own device. For enrolment keys, which must hold nothing else.", IsScoped: false),

        new(PeopleRead, "Look up people in the directory (limited fields).", IsScoped: false),
        new(PeopleManage, "Edit people records, such as who they report to. Integrations can also sync people from a directory, which creates and deactivates them. Privileged because approvals can go to someone's manager.", IsScoped: false, IsPrivileged: true),
        new(GroupsManage, "Create groups and manage membership.", IsScoped: false, IsPrivileged: true),

        new(ReportsRead, "Run reports and dashboards.", IsScoped: true),
        new(ReportsShare, "Share saved reports and dashboards, and change or delete shared ones. Shows nobody more tickets than they can see. Also needs reports.read.", IsScoped: false),

        new(MetadataManage, "Manage types, fields, forms and lifecycles.", IsScoped: false),
        new(RulesManage, "Manage form and validation rules on types.", IsScoped: false),
        new(AutomationManage, "Manage automation rules and read their run log. Rules change work items as the system, beyond the author's own access.", IsScoped: false, IsPrivileged: true),
        new(SlaManage, "Manage SLAs and business-hours calendars.", IsScoped: false),
        new(QueuesManage, "Manage queues and assignment groups.", IsScoped: false),

        new(IntegrationsManage, "Manage integration clients, API keys and webhooks.", IsScoped: false, IsPrivileged: true),
        new(EventsRead, "Read the event feed and receive webhooks: ids, types, statuses and changed field names of every work item event, never field values. Configuration item events also need cmdb.read.", IsScoped: false),
        new(EscalationsDeliver, "Integrations only: offer places to escalate to, receive the text people send there, and report the issue's status. Gives no access to work items.", IsScoped: false),

        new(RolesRead, "View roles and role assignments.", IsScoped: false),
        new(RolesManage, "Create and edit custom roles.", IsScoped: false, IsPrivileged: true),
        new(RolesAssign, "Assign non-privileged roles to people and groups.", IsScoped: false, IsPrivileged: true),
        new(RolesAssignPrivileged, "Assign privileged roles (Security Admin, System Administrator).", IsScoped: false, IsPrivileged: true),

        new(AnnouncementsManage, "Write service announcements, such as outages, that everyone or all staff see at the top of every page.", IsScoped: false),

        new(AuditRead, "Read the audit log.", IsScoped: false),
        new(SystemManage, "Manage system settings.", IsScoped: false, IsPrivileged: true),
    ];
}
