using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Noetrum.Authorization;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.ServiceDesk.Api;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.OData;
using Noetrum.Persistence;
using Noetrum.Persistence.SampleData;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.ServiceDesk;

/// <summary>The work item family: incidents, requests, problems, changes, tasks and admin-derived types.</summary>
public static partial class ServiceDeskModule
{
    public const string MergePatchContentType = "application/merge-patch+json";

    public static IServiceCollection AddServiceDeskModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<ServiceDeskDbContext>(configuration, ServiceDeskDbContext.SchemaName, migrationOrder: 20);
        services.AddSingleton(ServiceDeskSettings.ExportRows);
        services.AddSingleton(ServiceDeskSettings.CommandItems);
        services.AddSingleton(ServiceDeskSettings.AttachmentMegabytes);
        services.AddSingleton(ServiceDeskSettings.AttachmentsPerItem);
        services.AddSingleton(ServiceDeskSettings.AllowWatchersWithoutAccess);
        services.AddSingleton(ServiceDeskSettings.DaysToAnswerSurveys);
        services.AddSingleton(ServiceDeskSettings.Chats);
        services.AddSingleton(ServiceDeskSettings.MinutesToAnswerChats);
        services.AddSingleton(ServiceDeskSettings.MaxChatsPerAgent);
        services.TryAddScoped<IAttachmentStore, DatabaseAttachmentStore>();
        services.AddOptions<AttachmentOptions>()
            .BindConfiguration(AttachmentOptions.SectionName)
            .Validate(o => o.IsValid(), "Attachments:BlockedExtensions must be file name endings separated by commas, such as .exe,.bat.")
            .ValidateOnStart();
        services.AddSingleton(sp => ServiceDeskSettings.AlertIncidentsPerHour(sp.GetRequiredService<IOptionsMonitor<AlertOptions>>()));
        services.TryAddScoped<WorkItemService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IStartupSeed, ApprovalPolicyUpgrades>());
        services.TryAddScoped<ApprovalStarter>();
        services.TryAddScoped<EscalationService>();
        services.TryAddScoped<EscalationDeliveryService>();
        services.TryAddScoped<ApprovalService>();
        services.TryAddScoped<CatalogItemService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValueListUsage, CatalogListUsage>());
        services.TryAddScoped<CatalogRequestService>();
        services.TryAddScoped<FulfilmentService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IOutboxHandler, FulfilmentOutboxHandler>());
        services.TryAddScoped<WatcherService>();
        services.TryAddScoped<IWorkItemWatchers>(sp => sp.GetRequiredService<WatcherService>());
        services.TryAddScoped<TeamAssigner>();
        services.TryAddScoped<TeamAssignmentService>();
        services.TryAddScoped<RecurringTicketService>();
        services.TryAddScoped<RecurringTicketRunner>();
        services.AddOptions<RecurringTicketOptions>()
            .BindConfiguration(RecurringTicketOptions.SectionName)
            .Validate(o => o.IsValid(), "RecurringTickets:PollInterval must be 5 seconds to 1 hour.")
            .ValidateOnStart();
        services.AddHostedService<RecurringTicketScheduler>();
        services.TryAddScoped<TimeEntryService>();
        services.TryAddScoped<SurveyService>();
        services.TryAddScoped<IWorkItemSurveys>(sp => sp.GetRequiredService<SurveyService>());
        services.TryAddScoped<ApprovalPolicyService>();
        services.TryAddScoped<SavedViewService>();
        services.TryAddScoped<WorkItemCommandService>();
        services.TryAddScoped<WorkItemCommandRunner>();
        services.TryAddScoped<WorkItemReportService>();
        services.TryAddScoped<ReportFigureService>();
        services.TryAddScoped<ReportSharing>();
        services.TryAddScoped<SavedReportService>();
        services.TryAddScoped<DashboardService>();
        services.TryAddScoped<HomePageService>();
        services.TryAddScoped<ReleaseService>();
        services.TryAddScoped<ChatService>();
        services.TryAddScoped<ChatSweeper>();
        services.AddOptions<LiveChatOptions>()
            .BindConfiguration(LiveChatOptions.SectionName)
            .Validate(o => o.IsValid(), "LiveChat:PollInterval must be 1 second to 5 minutes.")
            .ValidateOnStart();
        services.AddHostedService<ChatSweepScheduler>();
        services.AddOptions<AlertOptions>()
            .BindConfiguration(AlertOptions.SectionName)
            .Validate(o => o.IsValid(), "Alerts:MaxIncidentsPerHour must be 0 (off) to 1000.")
            .ValidateOnStart();
        services.AddOptions<ApprovalOptions>()
            .BindConfiguration(ApprovalOptions.SectionName)
            .Validate(o => o.IsValid(), "Approvals:ReminderAfter must be 1 hour to 30 days, MaxReminders 0 to 10, ReminderPollInterval 5 seconds to 1 hour, and ExpireAfter (if set) 1 hour to 90 days.")
            .ValidateOnStart();
        services.TryAddScoped<ApprovalReminderRunner>();
        services.AddHostedService<ApprovalReminderScheduler>();
        services.TryAddScoped<IWorkItemAutomation, WorkItemAutomation>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<ISampleDataLoader, ServiceDeskSampleData>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<ISampleDataLoader, CatalogSampleData>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<ISampleDataLoader, WorkbenchSampleData>());
        services.TryAddScoped<IWorkItemIntake, WorkItemIntake>();
        services.TryAddScoped<IWorkItemReader>(sp => sp.GetRequiredService<IWorkItemAutomation>());
        services.TryAddScoped<IWorkItemVisibility, WorkItemVisibility>();
        services.TryAddScoped<IWorkItemFinder, WorkItemFinder>();
        services.TryAddScoped<TypeApiDocument>();
        return services;
    }

    public static IEndpointRouteBuilder MapServiceDeskEndpoints(this IEndpointRouteBuilder api)
    {
        var items = api.MapGroup("/work-items").WithTags("Work items");

        // Endpoint policies require the permission at any scope; WorkItemService applies the scope per record.
        items.MapPost("/", WorkItemEndpoints.Create)
            .WithName("CreateWorkItem")
            .WithSummary("Create a work item of any concrete work item type, including admin-derived types.")
            .RequirePermission(CorePermissions.WorkItemsCreate);

        items.MapGet("/", WorkItemEndpoints.List)
            .WithName("ListWorkItems")
            .WithSummary("Work items visible to the caller, newest first unless 'sort' says otherwise. Page with 'cursor'; narrow with a JSON Logic 'filter' or a text search 'q'. "
                + "Days in 'q' are in the time zone the X-Time-Zone header names (such as Europe/London), else UTC.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        items.MapGet("/groups", WorkItemEndpoints.Groups)
            .WithName("GroupWorkItems")
            .WithSummary("How many work items visible to the caller match the list filters under each value of 'by': "
                + "assigneeId, assignmentGroupId, priority, stateCategory, status or typeKey. Each group has the filter that lists its items.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        items.MapGet("/export", WorkItemEndpoints.Export)
            .WithName("ExportWorkItems")
            .WithSummary("Work items visible to the caller that match the list filters, as CSV (at most 5,000; narrow the filter for more). Times are in the time zone the X-Time-Zone header names, else UTC.")
            .Produces<string>(StatusCodes.Status200OK, "text/csv")
            .RequirePermission(CorePermissions.WorkItemsRead);

        items.MapGet("/{id:guid}", WorkItemEndpoints.Get)
            .WithName("GetWorkItem")
            .WithSummary("A work item. The ETag header is the version to send as If-Match when updating.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        items.MapGet("/{id:guid}/capabilities", WorkItemEndpoints.Capabilities)
            .WithName("GetWorkItemCapabilities")
            .WithSummary("What the caller may do with this item within their permissions' scopes (update, assign, comment, write internal notes), "
                + "for showing only the controls that would work. Each action is still checked when made.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        items.MapPatch("/{id:guid}", WorkItemEndpoints.Update)
            .WithName("UpdateWorkItem")
            .WithSummary("Update a work item with JSON Merge Patch. Requires If-Match.")
            .Accepts<JsonObject>(MergePatchContentType)
            .RequirePermission(CorePermissions.WorkItemsUpdate);

        items.MapPost("/{id:guid}/notes", WorkItemEndpoints.AddNote)
            .WithName("AddWorkItemNote")
            .WithSummary("Add a Public or Internal note. Notes are append-only. Internal notes need workitems.read_internal on the item.")
            .RequirePermission(CorePermissions.WorkItemsComment);

        items.MapGet("/{id:guid}/notes", WorkItemEndpoints.ListNotes)
            .WithName("ListWorkItemNotes")
            .WithSummary("Notes on a work item, newest first. Internal notes are included only with workitems.read_internal.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        items.MapGet("/{id:guid}/timeline", WorkItemEndpoints.Timeline)
            .WithName("GetWorkItemTimeline")
            .WithSummary("Creation, changes and notes, newest first; 'show' narrows it to notes or changes. Without workitems.read_internal only status changes and public notes are shown.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        items.MapGet("/{id:guid}/attachments", AttachmentEndpoints.List)
            .WithName("ListWorkItemAttachments")
            .WithSummary("Files on a work item, newest first. Internal files are included only with workitems.read_internal.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        items.MapPost("/{id:guid}/attachments", AttachmentEndpoints.Add)
            .WithName("AddWorkItemAttachment")
            .WithSummary("Add a file, sent as the request body, with its 'fileName' and a 'visibility' of Public or Internal. Internal files need workitems.read_internal on the item. "
                + "Administrators limit the size and number, and files that run something (such as .exe) are refused.")
            .Accepts<Stream>(AttachmentEndpoints.ContentType)
            .RequirePermission(CorePermissions.WorkItemsAttach);

        items.MapGet("/{id:guid}/attachments/{attachmentId:guid}", AttachmentEndpoints.Download)
            .WithName("DownloadWorkItemAttachment")
            .WithSummary("Download a file. It's always sent as a download of no particular type, so browsers never open it as part of the app.")
            .Produces<Stream>(StatusCodes.Status200OK, AttachmentEndpoints.ContentType)
            .RequirePermission(CorePermissions.WorkItemsRead);

        items.MapDelete("/{id:guid}/attachments/{attachmentId:guid}", AttachmentEndpoints.Remove)
            .WithName("RemoveWorkItemAttachment")
            .WithSummary("Remove a file for good: one you added, or any with workitems.remove_attachments. The audit log keeps its name and hash.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        items.MapGet("/{id:guid}/watchers", WatcherEndpoints.Get)
            .WithName("ListWorkItemWatchers")
            .WithSummary("Whether you follow the item and, with workitems.read_internal, everyone who does.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        items.MapPut("/{id:guid}/watching", WatcherEndpoints.Watch)
            .WithName("WatchWorkItem")
            .WithSummary("Follow an item: you're notified of new notes and files you may see, and of status changes.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        items.MapDelete("/{id:guid}/watching", WatcherEndpoints.StopWatching)
            .WithName("StopWatchingWorkItem")
            .WithSummary("Stop following an item, including one you can't open but were made to follow.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        items.MapPut("/{id:guid}/watchers/{personId:guid}", WatcherEndpoints.Add)
            .WithName("AddWorkItemWatcher")
            .WithSummary("Make someone else follow an item. They must be able to open it, unless the system settings allow others: following gives no access.")
            .RequirePermission(CorePermissions.WorkItemsManageWatchers);

        items.MapDelete("/{id:guid}/watchers/{personId:guid}", WatcherEndpoints.Remove)
            .WithName("RemoveWorkItemWatcher")
            .WithSummary("Stop someone from following an item.")
            .RequirePermission(CorePermissions.WorkItemsManageWatchers);

        items.MapGet("/{id:guid}/time", TimeEntryEndpoints.Get)
            .WithName("GetWorkItemTime")
            .WithSummary("Time people spent on the item, with the total. Shown with workitems.read_internal; anyone else learns only whether they may log some.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        items.MapPost("/{id:guid}/time", TimeEntryEndpoints.Log)
            .WithName("LogWorkItemTime")
            .WithSummary("Add time you spent on the item.")
            .RequirePermission(CorePermissions.WorkItemsLogTime);

        items.MapDelete("/{id:guid}/time/{entryId:guid}", TimeEntryEndpoints.Remove)
            .WithName("RemoveWorkItemTime")
            .WithSummary("Remove time you logged, for example to enter it again. The audit log keeps it.")
            .RequirePermission(CorePermissions.WorkItemsLogTime);

        items.MapGet("/{id:guid}/survey", SurveyEndpoints.Get)
            .WithName("GetWorkItemSurvey")
            .WithSummary("The requester's rating of how the item was handled, and whether you can give it now. Shown to the requester and with workitems.read_internal.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        items.MapPut("/{id:guid}/survey", SurveyEndpoints.Answer)
            .WithName("AnswerWorkItemSurvey")
            .WithSummary("Rate how your resolved incident or request was handled, from 1 to 5, or change your rating. Only its requester can.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        items.MapGet("/{id:guid}/external-refs", TypeItemEndpoints.ListExternalRefs)
            .WithName("ListWorkItemExternalRefs")
            .WithSummary("Ids of this work item in other systems, by the integration that linked them.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        items.MapGet("/{id:guid}/relations", WorkItemEndpoints.ListRelations)
            .WithName("ListWorkItemRelations")
            .WithSummary("Work items related to this one (caused by, fixed by, duplicate of, related to), among those the caller can read.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        items.MapPost("/{id:guid}/relations", WorkItemEndpoints.AddRelation)
            .WithName("AddWorkItemRelation")
            .WithSummary("Relate this work item to another. Needs workitems.update on this item and read access to the other. Adding an existing relation returns it.")
            .RequirePermission(CorePermissions.WorkItemsUpdate);

        items.MapGet("/{id:guid}/fulfilment", WorkItemEndpoints.Fulfilment)
            .WithName("GetWorkItemFulfilment")
            .WithSummary("The fulfilment steps of a catalog request, from the request or any of its tasks, with what was requested. Empty for other work items.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        // Approvers may hold only workitems.approve, and a requester's manager not even that, so these check access per
        // approval rather than requiring a permission.
        items.MapGet("/{id:guid}/approvals", ApprovalEndpoints.List)
            .WithName("ListWorkItemApprovals")
            .WithSummary("Approvals of a work item, newest first: stages, approvers and decisions. Approvers without read access see the approvals they're named on.")
            .AllowAnyAuthenticatedUser();

        items.MapPost("/{id:guid}/approvals", ApprovalEndpoints.Request)
            .WithName("RequestWorkItemApproval")
            .WithSummary("Request approval under the policy matching the change's type or the request's catalog item. Approvers of every stage are fixed now; the people the item is for and who asks can't approve it.")
            .RequirePermission(CorePermissions.WorkItemsUpdate);

        items.MapPost("/{id:guid}/approvals/{approvalId:guid}/decisions", ApprovalEndpoints.Decide)
            .WithName("DecideWorkItemApproval")
            .WithSummary("Approve or reject the stage awaiting a decision, as one of its approvers. One approval completes a stage; one rejection rejects the request and needs a comment. Needs workitems.approve, unless named as the requester's manager.")
            .AllowAnyAuthenticatedUser();

        items.MapPost("/{id:guid}/approvals/{approvalId:guid}/cancel", ApprovalEndpoints.Cancel)
            .WithName("CancelWorkItemApproval")
            .WithSummary("Withdraw a pending approval request, for example to change the plan first.")
            .RequirePermission(CorePermissions.WorkItemsUpdate);

        api.MapGet("/approvals/mine", ApprovalEndpoints.Mine)
            .WithTags("Work items")
            .WithName("ListMyPendingApprovals")
            .WithSummary("Approvals waiting for the caller's decision, oldest first, with what each item is: a change's plans, window and risk, or a request's answers.")
            .AllowAnyAuthenticatedUser();

        api.MapPost("/alerts/{format}", AlertEndpoints.Ingest)
            .WithTags("Work items")
            .WithName("IngestAlerts")
            .WithSummary("Integrations only: open incidents from monitoring alerts and resolve them when the alert resolves. Formats: generic, alertmanager, azure-monitor, datadog. Repeats of a firing alert change nothing. 'type' picks the incident type (default incident); 'resolutionCode' is set when an alert resolves an incident that has none.")
            .Accepts<JsonObject>("application/json")
            .RequirePermission(CorePermissions.WorkItemsCreate);

        // Personal: each person sees and changes only their own views. Running one is a normal list request.
        var views = api.MapGroup("/me/work-item-views").WithTags("Work items");

        views.MapGet("/", SavedViewEndpoints.List)
            .WithName("ListMySavedViews")
            .WithSummary("Your saved work item views, by name. Run one by passing its filter (and search as q) to ListWorkItems.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        views.MapPost("/", SavedViewEndpoints.Create)
            .WithName("CreateSavedView")
            .WithSummary("Save a named work item list filter for yourself. Names are unique per person; at most 50 views.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        views.MapPut("/{id:guid}", SavedViewEndpoints.Update)
            .WithName("UpdateSavedView")
            .WithSummary("Replace one of your saved views' name, filter and search.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        views.MapDelete("/{id:guid}", SavedViewEndpoints.Delete)
            .WithName("DeleteSavedView")
            .WithSummary("Delete one of your saved views.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        api.MapODataEndpoints();

        api.MapGet("/reports/satisfaction", SurveyEndpoints.List)
            .WithTags("Reports")
            .WithName("ListSurveyAnswers")
            .WithSummary("The newest 50 ratings and comments requesters gave, on items within your reports.read scope whose internal notes you may read.")
            .RequirePermission(CorePermissions.ReportsRead);

        api.MapGet("/reports/work-items", ReportEndpoints.Summary)
            .WithTags("Reports")
            .WithName("GetWorkItemReport")
            .WithSummary("Dashboard counts over the work items within the caller's reports.read scope: open items by state, priority and type, "
                + "items created and resolved per day (in the time zone the X-Time-Zone header names, else UTC) over the last `days` (1-90, default 30), and the mean time to resolve. Optionally one core type.")
            .RequirePermission(CorePermissions.ReportsRead);

        MapSavedReports(api);
        MapReleases(api);
        MapChat(api);

        var recurring = api.MapGroup("/recurring-tickets").WithTags("Recurring tickets");

        recurring.MapGet("/", RecurringTicketEndpoints.List)
            .WithName("ListRecurringTickets")
            .WithSummary("Work items that are created on a schedule, by name, with when each is next.")
            .RequirePermission(CorePermissions.WorkItemsSchedule);

        recurring.MapPost("/", RecurringTicketEndpoints.Create)
            .WithName("CreateRecurringTicket")
            .WithSummary("Create a work item again and again, by day, week or month. You can schedule only what you could create yourself.")
            .RequirePermission(CorePermissions.WorkItemsSchedule);

        recurring.MapGet("/{id:guid}", RecurringTicketEndpoints.Get)
            .WithName("GetRecurringTicket")
            .WithSummary("A recurring ticket, with the last work item it created and why it last created none.")
            .RequirePermission(CorePermissions.WorkItemsSchedule);

        recurring.MapPut("/{id:guid}", RecurringTicketEndpoints.Update)
            .WithName("UpdateRecurringTicket")
            .WithSummary("Replace a recurring ticket. Needs If-Match with its etag.")
            .RequirePermission(CorePermissions.WorkItemsSchedule);

        recurring.MapDelete("/{id:guid}", RecurringTicketEndpoints.Delete)
            .WithName("DeleteRecurringTicket")
            .WithSummary("Delete a recurring ticket. The work items it created stay. Needs If-Match with its etag.")
            .RequirePermission(CorePermissions.WorkItemsSchedule);

        var teams = api.MapGroup("/automatic-assignment").WithTags("Automatic assignment");

        teams.MapGet("/", TeamAssignmentEndpoints.List)
            .WithName("ListAutomaticAssignment")
            .WithSummary("The groups whose work items are assigned to their members automatically, and how.")
            .RequirePermission(CorePermissions.QueuesManage);

        teams.MapPut("/{groupId:guid}", TeamAssignmentEndpoints.Set)
            .WithName("SetAutomaticAssignment")
            .WithSummary("Choose how a group's new work items find an assignee: not (Off), InTurn, or LeastOpen.")
            .RequirePermission(CorePermissions.QueuesManage);

        teams.MapGet("/{groupId:guid}/members", TeamAssignmentEndpoints.ListMembers)
            .WithName("ListAutomaticAssignmentMembers")
            .WithSummary("The group's members, their open work items, and whether each can be assigned some automatically.")
            .RequirePermission(CorePermissions.QueuesManage);

        teams.MapPut("/pauses/{personId:guid}", TeamAssignmentEndpoints.Pause)
            .WithName("PauseAutomaticAssignment")
            .WithSummary("Stop assigning work items to someone automatically, in every group, until a time or until it's ended.")
            .RequirePermission(CorePermissions.QueuesManage);

        teams.MapDelete("/pauses/{personId:guid}", TeamAssignmentEndpoints.Resume)
            .WithName("ResumeAutomaticAssignment")
            .WithSummary("Assign work items to someone automatically again.")
            .RequirePermission(CorePermissions.QueuesManage);

        api.MapGet("/me/assignment-pause", TeamAssignmentEndpoints.GetMine)
            .WithTags("Automatic assignment")
            .WithName("GetMyAssignmentPause")
            .WithSummary("Whether you've paused being assigned work items automatically.")
            .AllowAnyAuthenticatedUser();

        api.MapPut("/me/assignment-pause", TeamAssignmentEndpoints.PauseMine)
            .WithTags("Automatic assignment")
            .WithName("PauseMyAssignment")
            .WithSummary("Stop being assigned work items automatically, until a time or until you end it. People can still assign you some.")
            .AllowAnyAuthenticatedUser();

        api.MapDelete("/me/assignment-pause", TeamAssignmentEndpoints.ResumeMine)
            .WithTags("Automatic assignment")
            .WithName("ResumeMyAssignment")
            .WithSummary("Be assigned work items automatically again.")
            .AllowAnyAuthenticatedUser();

        var commands = api.MapGroup("/commands").WithTags("Commands");

        commands.MapGet("/", WorkItemCommandEndpoints.List)
            .WithName("ListWorkItemCommands")
            .WithSummary("Every command, active or not, for configuring them.")
            .RequirePermission(CorePermissions.MetadataManage);

        commands.MapGet("/{key}", WorkItemCommandEndpoints.Get)
            .WithName("GetWorkItemCommand")
            .WithSummary("A command. The ETag header is the version to send as If-Match.")
            .RequirePermission(CorePermissions.MetadataManage);

        commands.MapPost("/", WorkItemCommandEndpoints.Create)
            .WithName("CreateWorkItemCommand")
            .WithSummary("Add a one-click edit for a work item type and its derived types: a merge patch of fields other than title and description. "
                + "It's applied as the person clicking, so its values are checked then, like any edit.")
            .RequirePermission(CorePermissions.MetadataManage);

        commands.MapPut("/{key}", WorkItemCommandEndpoints.Update)
            .WithName("UpdateWorkItemCommand")
            .WithSummary("Replace a command's type, name, patch, order, active flag and note, and its roles if given. Requires If-Match.")
            .RequirePermission(CorePermissions.MetadataManage);

        commands.MapDelete("/{key}", WorkItemCommandEndpoints.Delete)
            .WithName("DeleteWorkItemCommand")
            .WithSummary("Delete a command. Requires If-Match.")
            .RequirePermission(CorePermissions.MetadataManage);

        api.MapGet("/types/{typeKey}/commands", WorkItemCommandEndpoints.ListForType)
            .WithTags("Commands")
            .WithName("ListWorkItemCommandsForType")
            .WithSummary("The active commands your roles include for items of this type, with those of the types it derives from, in order. "
                + "Run one with POST /api/v1/work-items/{id}/commands/{key}.")
            .RequirePermission(CorePermissions.WorkItemsUpdate);

        api.MapGet("/me/commands", WorkItemCommandEndpoints.ListMine)
            .WithTags("Commands")
            .WithName("ListMyWorkItemCommands")
            .WithSummary("Every active command your roles include, of any type.")
            .RequirePermission(CorePermissions.WorkItemsUpdate);

        api.MapGet("/command-roles", WorkItemCommandEndpoints.ListRoles)
            .WithTags("Commands")
            .WithName("ListWorkItemCommandRoles")
            .WithSummary("The roles a command can be limited to, by name.")
            .RequirePermission(CorePermissions.MetadataManage);

        items.MapPost("/{id:guid}/commands/{key}", WorkItemCommandEndpoints.Run)
            .WithName("RunWorkItemCommand")
            .WithSummary("Run a command on a work item, as an edit by you, with its note if you send one. Requires If-Match.")
            .RequirePermission(CorePermissions.WorkItemsUpdate);

        commands.MapPost("/{key}/preview", WorkItemCommandEndpoints.Preview)
            .WithName("PreviewWorkItemCommand")
            .WithSummary("Which of the chosen work items, or of those a filter and search match, a command can be run on. Changes nothing.")
            .RequirePermission(CorePermissions.WorkItemsUpdate);

        commands.MapPost("/{key}/run", WorkItemCommandEndpoints.RunOnMany)
            .WithName("RunWorkItemCommandOnMany")
            .WithSummary("Run a command on up to 200 work items, each as an edit by you. Items that refuse it are skipped and say why; the others still change.")
            .RequirePermission(CorePermissions.WorkItemsUpdate);

        items.MapPost("/bulk-update/preview", WorkItemCommandEndpoints.PreviewBulkUpdate)
            .WithName("PreviewWorkItemBulkUpdate")
            .WithSummary("Which of the chosen work items, or of those a filter and search match, a bulk update of this type can change. Changes nothing.")
            .RequirePermission(CorePermissions.WorkItemsUpdate)
            .RequirePermission(CorePermissions.WorkItemsBulkUpdate);

        items.MapPost("/bulk-update", WorkItemCommandEndpoints.BulkUpdate)
            .WithName("BulkUpdateWorkItems")
            .WithSummary("Set the same fields on many work items (up to 200 unless the system settings say otherwise), each as an edit by you, with a note if you send one. "
                + "Items that refuse it are skipped and say why; the others still change.")
            .RequirePermission(CorePermissions.WorkItemsUpdate)
            .RequirePermission(CorePermissions.WorkItemsBulkUpdate);

        items.MapGet("/bulk-runs", WorkItemCommandEndpoints.ListRuns)
            .WithName("ListWorkItemBulkRuns")
            .WithSummary("Your bulk updates and commands run on many work items in the last 30 days, newest first, at most 50. Holders of workitems.undo_any see everyone's.")
            .RequirePermission(CorePermissions.WorkItemsUpdate)
            .RequirePermission(CorePermissions.WorkItemsBulkUpdate);

        items.MapPost("/bulk-runs/{runId:guid}/undo", WorkItemCommandEndpoints.UndoRun)
            .WithName("UndoWorkItemBulkRun")
            .WithSummary("Give the work items back the values a bulk update or command replaced, each as an edit by you. Values changed again since are left as they are. "
                + "Items that refuse it are skipped and say why; repeat it to try those again. Notes stay.")
            .RequirePermission(CorePermissions.WorkItemsUpdate)
            .RequirePermission(CorePermissions.WorkItemsBulkUpdate);

        var catalog = api.MapGroup("/catalog").WithTags("Service catalog");

        catalog.MapGet("/", CatalogEndpoints.ListOffers)
            .WithName("ListCatalog")
            .WithSummary("What the caller can request, with the questions each item asks.")
            .RequirePermission(CorePermissions.WorkItemsCreate);

        catalog.MapGet("/{key}", CatalogEndpoints.GetOffer)
            .WithName("GetCatalogOffer")
            .WithSummary("One item the caller can request.")
            .RequirePermission(CorePermissions.WorkItemsCreate);

        catalog.MapPost("/{key}/requests", CatalogEndpoints.Submit)
            .WithName("SubmitCatalogRequest")
            .WithSummary("Request a catalog item. Creates a service request with the answers and, when the item needs it, asks for approval; refused if no one can approve it.")
            .RequirePermission(CorePermissions.WorkItemsCreate);

        var catalogItems = api.MapGroup("/catalog-items").WithTags("Service catalog");

        catalogItems.MapGet("/", CatalogEndpoints.List)
            .WithName("ListCatalogItems")
            .WithSummary("Every catalog item, inactive ones included, for managing them.")
            .RequirePermission(CorePermissions.CatalogManage);

        catalogItems.MapGet("/{key}", CatalogEndpoints.Get)
            .WithName("GetCatalogItem")
            .WithSummary("A catalog item. The ETag header is the version to send as If-Match.")
            .RequirePermission(CorePermissions.CatalogManage);

        catalogItems.MapPost("/", CatalogEndpoints.Create)
            .WithName("CreateCatalogItem")
            .WithSummary("Add something people can request, with the questions to ask.")
            .RequirePermission(CorePermissions.CatalogManage);

        catalogItems.MapPut("/{key}", CatalogEndpoints.Update)
            .WithName("UpdateCatalogItem")
            .WithSummary("Replace a catalog item. Requests already made keep their answers. Changing or removing its approval policy also needs approvals.manage. Requires If-Match.")
            .RequirePermission(CorePermissions.CatalogManage);

        catalogItems.MapDelete("/{key}", CatalogEndpoints.Delete)
            .WithName("DeleteCatalogItem")
            .WithSummary("Delete a catalog item. Requests already made keep their answers and still need their approval. Requires If-Match.")
            .RequirePermission(CorePermissions.CatalogManage);

        api.MapGet("/catalog-policies", CatalogEndpoints.ListPolicies)
            .WithTags("Service catalog")
            .WithName("ListCatalogPolicies")
            .WithSummary("Active approval policies a catalog item can name.")
            .RequirePermission(CorePermissions.CatalogManage);

        var policies = api.MapGroup("/approval-policies").WithTags("Approval policies");

        policies.MapGet("/", ApprovalEndpoints.ListPolicies)
            .WithName("ListApprovalPolicies")
            .WithSummary("Which changes and service requests need approval, and the stages it goes through.")
            .RequirePermission(CorePermissions.ApprovalsManage);

        policies.MapGet("/{key}", ApprovalEndpoints.GetPolicy)
            .WithName("GetApprovalPolicy")
            .WithSummary("An approval policy. The ETag header is the version to send as If-Match.")
            .RequirePermission(CorePermissions.ApprovalsManage);

        policies.MapPost("/", ApprovalEndpoints.CreatePolicy)
            .WithName("CreateApprovalPolicy")
            .WithSummary("Add a policy for a change type. Only one active policy may cover each change type.")
            .RequirePermission(CorePermissions.ApprovalsManage);

        policies.MapPut("/{key}", ApprovalEndpoints.UpdatePolicy)
            .WithName("UpdateApprovalPolicy")
            .WithSummary("Replace a policy's name, change type, stages and active flag. Approvals already requested keep their stages. Requires If-Match.")
            .RequirePermission(CorePermissions.ApprovalsManage);

        policies.MapDelete("/{key}", ApprovalEndpoints.DeletePolicy)
            .WithName("DeleteApprovalPolicy")
            .WithSummary("Delete a policy; changes of its type then need no approval. Refused while catalog items or open requests use it. Requires If-Match.")
            .RequirePermission(CorePermissions.ApprovalsManage);

        items.MapDelete("/{id:guid}/relations/{relationId:guid}", WorkItemEndpoints.RemoveRelation)
            .WithName("RemoveWorkItemRelation")
            .WithSummary("Remove a relation from either of its items. Needs workitems.update on the item in the path.")
            .RequirePermission(CorePermissions.WorkItemsUpdate);

        MapEscalations(api, items);

        // The same operations scoped to one type, so generated clients get a typed model per type (see the live document).
        var typed = api.MapGroup("/types/{typeKey}/items").WithTags("Work items by type");

        typed.MapGet("/", TypeItemEndpoints.List)
            .WithName("ListWorkItemsOfType")
            .WithSummary("Work items of exactly this type (not derived types) visible to the caller, newest first.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        typed.MapPost("/", TypeItemEndpoints.Create)
            .WithName("CreateWorkItemOfType")
            .WithSummary("Create a work item of this type. Leave typeKey out of the body.")
            .RequirePermission(CorePermissions.WorkItemsCreate);

        typed.MapGet("/{id:guid}", TypeItemEndpoints.Get)
            .WithName("GetWorkItemOfType")
            .WithSummary("A work item of this type, with its ETag. Items of other types are not found here.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        typed.MapPatch("/{id:guid}", TypeItemEndpoints.Update)
            .WithName("UpdateWorkItemOfType")
            .WithSummary("Update a work item of this type with JSON Merge Patch. Requires If-Match.")
            .Accepts<JsonObject>(MergePatchContentType)
            .RequirePermission(CorePermissions.WorkItemsUpdate);

        typed.MapGet("/external/{externalId}", TypeItemEndpoints.GetByExternalId)
            .WithName("GetWorkItemByExternalId")
            .WithSummary("The work item the calling integration linked to this external id.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        typed.MapPost("/external", TypeItemEndpoints.UpsertBatch)
            .WithName("UpsertWorkItemsByExternalId")
            .WithSummary("Integrations only: upsert up to 100 items by external id in one call, each as PUT .../external/{externalId} without preconditions would. Entries succeed or fail independently; the response says which.")
            .RequirePermission(CorePermissions.WorkItemsCreate);

        typed.MapPut("/external/{externalId}", TypeItemEndpoints.Upsert)
            .WithName("UpsertWorkItemByExternalId")
            .WithSummary("Integrations only: create the work item linked to this external id (201) or merge-patch it (200). Ids are per integration. If-None-Match: * only creates; If-Match only updates that version.")
            .RequirePermission(CorePermissions.WorkItemsCreate);

        api.MapGet("/openapi/types.json", TypeItemEndpoints.LiveDocument)
            .WithTags("Work items by type")
            .WithName("GetLiveTypeApiDocument")
            .WithSummary("Live OpenAPI 3.1 document for /types/{key}/items with this installation's types, fields, choices and statuses. Signed-in users only.")
            .Produces<JsonObject>()
            .AllowAnyAuthenticatedUser();

        return api;
    }

    /// <summary>Sending work items to another team's tracker: first what people do, then what the delivering integration does.</summary>
    private static void MapEscalations(IEndpointRouteBuilder api, RouteGroupBuilder items)
    {
        api.MapGet("/escalation-destinations", EscalationEndpoints.ListDestinations)
            .WithTags("Escalations")
            .WithName("ListEscalationDestinations")
            .WithSummary("Where work items can be sent, such as Jira projects. Empty until a connector offers some.")
            .RequirePermission(CorePermissions.WorkItemsEscalate);

        items.MapGet("/{id:guid}/escalations", EscalationEndpoints.List)
            .WithTags("Escalations")
            .WithName("ListWorkItemEscalations")
            .WithSummary("Where this work item was sent, newest first, with the issue there and its status.")
            .RequirePermission(CorePermissions.WorkItemsReadInternal);

        items.MapPost("/{id:guid}/escalations", EscalationEndpoints.Send)
            .WithTags("Escalations")
            .WithName("EscalateWorkItem")
            .WithSummary("Send this work item to another team's tracker. Only the title and description in the request are sent, with the work item's number and a link.")
            .RequirePermission(CorePermissions.WorkItemsEscalate);

        items.MapPost("/{id:guid}/escalations/{escalationId:guid}/cancel", EscalationEndpoints.Cancel)
            .WithTags("Escalations")
            .WithName("CancelWorkItemEscalation")
            .WithSummary("Withdraw an escalation that is still waiting to be delivered.")
            .RequirePermission(CorePermissions.WorkItemsEscalate);

        var delivery = api.MapGroup("/escalations").WithTags("Escalations");

        delivery.MapPut("/destinations", EscalationEndpoints.Offer)
            .WithName("OfferEscalationDestinations")
            .WithSummary("Integrations only: replace the destinations this integration delivers to. Ones left out are no longer offered.")
            .RequirePermission(CorePermissions.EscalationsDeliver);

        delivery.MapGet("/pending", EscalationEndpoints.ListPending)
            .WithName("ListPendingEscalations")
            .WithSummary("Integrations only: up to 50 escalations waiting for this integration to deliver them, oldest first.")
            .RequirePermission(CorePermissions.EscalationsDeliver);

        delivery.MapGet("/tracked", EscalationEndpoints.ListTracked)
            .WithName("ListTrackedEscalations")
            .WithSummary("Integrations only: issues this integration reported, as last reported, to check for changes. Leaves out those finished or missing for 30 days.")
            .RequirePermission(CorePermissions.EscalationsDeliver);

        delivery.MapPut("/{escalationId:guid}/issue", EscalationEndpoints.ReportIssue)
            .WithName("ReportEscalatedIssue")
            .WithSummary("Integrations only: report the issue made for an escalation, or its new status. Reporting the same again changes nothing.")
            .RequirePermission(CorePermissions.EscalationsDeliver);

        delivery.MapPost("/{escalationId:guid}/failure", EscalationEndpoints.ReportFailure)
            .WithName("ReportEscalationFailure")
            .WithSummary("Integrations only: report that the other system refused an escalation, so trying again is pointless.")
            .RequirePermission(CorePermissions.EscalationsDeliver);
    }
}
