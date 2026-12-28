using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence.Auditing;
using Noetrum.Persistence.SampleData;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.ServiceDesk.Data;

/// <summary>Sample commands for each kind of ticket, and saved views for the sample staff who sign in.</summary>
internal sealed class WorkbenchSampleData(ServiceDeskDbContext db, WorkItemCommandService commands, TimeProvider timeProvider) : ISampleDataLoader
{
    internal static CreateWorkItemCommandRequest[] Commands(SampleDataSet data)
    {
        var network = data.Get(SampleDataSet.Kinds.Group, "network").ToString();
        return
        [
            new("start_work", "work_item", "Start work", new() { ["status"] = "in_progress" }, Order: 10),
            new("waiting_for_requester", "incident", "Waiting for the requester", new() { ["status"] = "on_hold" }, Order: 20,
                NoteTemplate: "We need a little more information to continue. Could you tell us when it last happened, and what you were doing?", NoteVisibility: NoteVisibility.Public),
            new("waiting_for_vendor", "incident", "Waiting for the vendor", new() { ["status"] = "on_hold" }, Order: 30, NoteTemplate: "Vendor case number: "),
            new("send_to_network", "incident", "Send to Network", new() { ["category"] = "network", ["subcategory"] = null, ["assignmentGroupId"] = network, ["assigneeId"] = null }, Order: 40,
                NoteTemplate: "Checked so far: "),
            new("declare_major", "incident", "Declare a major incident", new() { ["majorIncident"] = true, ["priority"] = 1, ["severity"] = 1, ["impact"] = 1, ["urgency"] = 1 }, Order: 50,
                Roles: ["team_lead", "service_desk_manager"]),
            new("resolve_guidance", "incident", "Resolve: explained how", new() { ["status"] = "resolved", ["resolutionCode"] = "user_guidance", ["resolutionNotes"] = "Explained how to do it." }, Order: 60),
            new("fulfilled", "service_request", "Fulfilled", new() { ["status"] = "resolved", ["resolutionCode"] = "fulfilled", ["resolutionNotes"] = "Done as requested." }, Order: 20),
            new("known_error", "problem", "Mark as a known error", new() { ["knownError"] = true }, Order: 20, NoteTemplate: "Root cause and workaround are written down."),
            new("change_successful", "change", "Finished successfully", new() { ["status"] = "resolved", ["resolutionCode"] = "successful", ["resolutionNotes"] = "Implemented and tested as planned." }, Order: 20),
            new("task_done", "task", "Done", new() { ["status"] = "resolved" }, Order: 20),
        ];
    }

    private static readonly (string Owner, string Name, string Filter)[] Views =
    [
        ("agent", "Unassigned and new", """{"and":[{"==":[{"var":"stateCategory"},"New"]},{"==":[{"var":"assigneeId"},null]}]}"""),
        ("agent", "On hold", """{"==":[{"var":"stateCategory"},"Pending"]}"""),
        ("lead", "Urgent and open", """{"and":[{"<=":[{"var":"priority"},2]},{"in":[{"var":"stateCategory"},["New","Active","Pending"]]}]}"""),
        ("lead", "Resolved this week", """{">=":[{"var":"resolvedAt"},{"ago":[7,"days"]}]}"""),
        ("manager", "Open major incidents", """{"and":[{"==":[{"var":"majorIncident"},true]},{"in":[{"var":"stateCategory"},["New","Active","Pending"]]}]}"""),
        ("manager", "Changes in the next two weeks", """{"and":[{"==":[{"var":"coreTypeKey"},"change"]},{"<=":[{"var":"plannedStartAt"},{"fromNow":[14,"days"]}]},{">=":[{"var":"plannedStartAt"},{"ago":[1,"days"]}]}]}"""),
        ("manager", "Open requests", """{"and":[{"==":[{"var":"coreTypeKey"},"service_request"]},{"in":[{"var":"stateCategory"},["New","Active","Pending"]]}]}"""),
    ];

    public int Order => 45;

    // Commands and views alone don't mean the database is in use; the work items loader checks for that.
    public Task<bool> HasDataAsync(CancellationToken cancellationToken) => Task.FromResult(false);

    public async Task LoadAsync(SampleDataSet data, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        using var actor = AuditActorScope.Begin(AuditActor.Automation(SampleDataSet.ActorName));
        var existing = await db.WorkItemCommands.Select(c => c.Key).ToListAsync(cancellationToken);
        foreach (var command in Commands(data).Where(c => !existing.Contains(c.Key)))
        {
            SampleDataSet.Check(command.Key, (await commands.CreateAsync(command, cancellationToken)).Error?.Errors);
        }

        var now = timeProvider.GetUtcNow();
        foreach (var (owner, name, filter) in Views)
        {
            var ownerId = data.Get(SampleDataSet.Kinds.Person, owner);
            if (!WorkItemFilter.TryParse(filter, now, out _, out var problem))
            {
                throw new InvalidOperationException($"Sample view '{name}' has a bad filter: {problem}");
            }

            if (!await db.SavedViews.AnyAsync(v => v.OwnerId == ownerId && v.Name == name, cancellationToken))
            {
                db.SavedViews.Add(new SavedView(OrderedIds.Next(now), ownerId, name, filter, search: null, now));
            }
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
