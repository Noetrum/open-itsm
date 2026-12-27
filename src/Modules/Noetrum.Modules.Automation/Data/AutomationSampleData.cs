using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Noetrum.Modules.Automation.Application;
using Noetrum.Modules.Automation.Contracts;
using Noetrum.Modules.Automation.Domain;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Persistence.Auditing;
using Noetrum.Persistence.SampleData;

namespace Noetrum.Modules.Automation.Data;

/// <summary>
/// Sample automation rules, one for each common use: routing, telling people, follow-up work, and scheduled reminders
/// and clean-up. They're live, so they also run for the sample tickets and fill the run log.
/// </summary>
internal sealed class AutomationSampleData(AutomationDbContext db, AutomationRuleService rules) : ISampleDataLoader
{
    internal static CreateAutomationRuleRequest[] Rules(SampleDataSet data)
    {
        Guid Group(string key) => data.Get(SampleDataSet.Kinds.Group, key);
        return
        [
            new("route_network_incidents", "Send network incidents to the Network team", "incident", [WorkItemEvents.Created, WorkItemEvents.Updated],
                [new(ActionKind.Assign, AssignmentGroupId: Group("network"))],
                Json("""{"and":[{"==":[{"var":"category"},"network"]},{"==":[{"var":"stateCategory"},"New"]},{"==":[{"var":"assigneeId"},null]},{"!=":[{"var":"assignmentGroupId"},"GROUP"]}]}""", Group("network")),
                "New incidents in the Network category that nobody has picked up yet.", Order: 10),
            new("major_incident_alert", "Tell the team about a major incident", "incident", [WorkItemEvents.Updated],
                [
                    new(ActionKind.Notify, Recipients: [NotifyRecipient.Assignee, NotifyRecipient.AssignmentGroup], Message: "This is now a major incident. Post an update for users every 30 minutes."),
                    new(ActionKind.AddNote, Body: "Major incident declared. Follow the major incident checklist in the knowledge base.", Visibility: "Internal"),
                ],
                Json("""{"and":[{"==":[{"var":"majorIncident"},true]},{"in":["majorIncident",{"var":"event.changedFields"}]}]}"""),
                "Runs once, when the major incident flag is set.", Order: 20),
            new("critical_incident_review", "Review every critical incident", "incident", [WorkItemEvents.StateChanged],
                [
                    new(ActionKind.CreateWorkItem, TypeKey: "task", Title: Json("""{"cat":["Review ",{"var":"number"},": ",{"var":"title"}]}"""),
                        Description: "Write down what happened, what helped, and what would prevent it. Raise a problem if the cause isn't known.",
                        Priority: 3, AssignmentGroupId: Group("service-desk")),
                ],
                Json("""{"and":[{"==":[{"var":"priority"},1]},{"==":[{"var":"stateCategory"},"Resolved"]},{"==":[{"var":"event.toStatus"},"resolved"]}]}"""),
                "Opens a review task when a priority 1 incident is resolved.", Order: 30),
            new("remind_on_hold", "Remind about tickets on hold", "work_item", [AutomationRule.ScheduleTrigger],
                [new(ActionKind.Notify, Recipients: [NotifyRecipient.Assignee], Message: "On hold for three days or more. Chase it, or take it off hold.")],
                Description: "Every day, for as long as nothing changes on the ticket.",
                Order: 40, Schedule: new(60, Json("""{"and":[{"==":[{"var":"stateCategory"},"Pending"]},{"<":[{"var":"updatedAt"},{"ago":[3,"days"]}]}]}"""), RepeatEveryMinutes: 24 * 60)),
            new("close_resolved_incidents", "Close incidents a week after they're resolved", "incident", [AutomationRule.ScheduleTrigger],
                [new(ActionKind.SetStatus, Status: "closed")],
                Description: "Gives the requester a week to say it isn't fixed.",
                Order: 50, Schedule: new(60, Json("""{"and":[{"==":[{"var":"stateCategory"},"Resolved"]},{"<":[{"var":"resolvedAt"},{"ago":[7,"days"]}]}]}"""))),
            new("escalate_waiting_requests", "Raise the priority of requests nobody has started", "service_request", [AutomationRule.ScheduleTrigger],
                [new(ActionKind.SetFields, Assignments: new JsonObject { ["priority"] = 2 })],
                Description: "An example that is turned off: requests still new after five days become priority 2.",
                IsEnabled: false, Order: 60,
                Schedule: new(60, Json("""{"and":[{"==":[{"var":"stateCategory"},"New"]},{">":[{"var":"priority"},2]},{"<":[{"var":"createdAt"},{"ago":[5,"days"]}]}]}"""))),
        ];
    }

    public int Order => 26;

    public Task<bool> HasDataAsync(CancellationToken cancellationToken) => db.Rules.AnyAsync(cancellationToken);

    public async Task LoadAsync(SampleDataSet data, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(data);
        using var actor = AuditActorScope.Begin(AuditActor.Automation(SampleDataSet.ActorName));
        foreach (var rule in Rules(data))
        {
            SampleDataSet.Check(rule.Key, (await rules.CreateAsync(rule, cancellationToken)).Error?.Errors);
        }
    }

    private static JsonObject Json(string json, Guid? group = null) =>
        JsonNode.Parse(json.Replace("GROUP", group?.ToString() ?? string.Empty, StringComparison.Ordinal))!.AsObject();
}
