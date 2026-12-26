using System.Text.Json.Nodes;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.Automation.Tests;

/// <summary><c>work_item</c> (abstract) → <c>incident</c> → <c>security_incident</c>, plus <c>task</c> and a CI type.</summary>
internal sealed class FakeSchemas : ITypeSchemaService
{
    private static readonly Dictionary<string, TypeSchemaInfo> Types = new(StringComparer.Ordinal)
    {
        ["work_item"] = new("work_item", "Work Item", BaseFamily.WorkItem, true, ["work_item"], "work_item"),
        ["incident"] = new("incident", "Incident", BaseFamily.WorkItem, false, ["work_item", "incident"], "incident"),
        ["security_incident"] = new("security_incident", "Security Incident", BaseFamily.WorkItem, false, ["work_item", "incident", "security_incident"], "incident"),
        ["task"] = new("task", "Task", BaseFamily.WorkItem, false, ["work_item", "task"], "task"),
        ["server"] = new("server", "Server", BaseFamily.ConfigurationItem, false, ["configuration_item", "server"], "server"),
    };

    public Task<TypeSchemaInfo?> GetTypeAsync(string typeKey, CancellationToken cancellationToken) => Task.FromResult(Types.GetValueOrDefault(typeKey));

    public Task<PreparedRecord> PrepareAsync(string typeKey, JsonObject record, JsonObject? previous, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<LifecycleInfo?> GetLifecycleAsync(string typeKey, CancellationToken cancellationToken) => throw new NotSupportedException();
}

/// <summary>Work items as JSON records. Updates apply the merge patch; tests can script failures and conflicts.</summary>
internal sealed class FakeWorkItems : IWorkItemAutomation
{
    public static readonly Guid Requester = Guid.Parse("00000000-0000-0000-0000-00000000a11c");

    public Dictionary<Guid, (string TypeKey, JsonObject Record)> Items { get; } = [];

    public List<(Guid Id, JsonObject Patch, EventCause Cause)> Updates { get; } = [];

    public List<(AutomationWorkItemRequest Request, EventCause Cause)> Creates { get; } = [];

    public List<(Guid Id, Guid NoteId, string Body, string Visibility, EventCause Cause)> Notes { get; } = [];

    /// <summary>Rejects the next update with these errors.</summary>
    public Queue<string[]> UpdateErrors { get; } = new();

    /// <summary>Reports a conflict on the next N updates.</summary>
    public int Conflicts { get; set; }

    public Task<NoteSnapshot?> GetNoteAsync(Guid noteId, CancellationToken cancellationToken) => Task.FromResult<NoteSnapshot?>(null);

    public Guid Add(string typeKey, string json)
    {
        var id = Guid.NewGuid();
        var record = JsonNode.Parse(json)!.AsObject();
        record["id"] = id.ToString();
        record["typeKey"] = typeKey;
        record["requesterId"] = Requester.ToString();
        Items[id] = (typeKey, record);
        return id;
    }

    public Task<WorkItemSnapshot?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Items.TryGetValue(id, out var item) ? new WorkItemSnapshot(id, item.TypeKey, Requester, (JsonObject)item.Record.DeepClone()) : null);

    public Task<WorkItemCommandResult> UpdateAsync(Guid id, JsonObject patch, EventCause cause, CancellationToken cancellationToken)
    {
        if (Conflicts > 0)
        {
            Conflicts--;
            return Task.FromResult(new WorkItemCommandResult(id, [], IsConflict: true));
        }

        if (UpdateErrors.TryDequeue(out var errors))
        {
            return Task.FromResult(new WorkItemCommandResult(id, errors));
        }

        Updates.Add((id, (JsonObject)patch.DeepClone(), cause));
        var record = Items[id].Record;
        foreach (var (key, value) in patch)
        {
            if (key == "ext" && value is JsonObject ext)
            {
                var target = record["ext"] as JsonObject ?? [];
                foreach (var (field, fieldValue) in ext)
                {
                    target[field] = fieldValue?.DeepClone();
                }

                record["ext"] = target;
            }
            else
            {
                record[key] = value?.DeepClone();
            }
        }

        return Task.FromResult(new WorkItemCommandResult(id, []));
    }

    public Task<WorkItemCommandResult> CreateAsync(AutomationWorkItemRequest request, EventCause cause, CancellationToken cancellationToken)
    {
        Creates.Add((request, cause));
        var id = Add(request.TypeKey, $$"""{"title": "{{request.Title}}"}""");
        return Task.FromResult(new WorkItemCommandResult(id, []));
    }

    public Task<WorkItemCommandResult> AddNoteAsync(Guid id, Guid noteId, string body, string visibility, EventCause cause, CancellationToken cancellationToken)
    {
        if (!Notes.Exists(n => n.NoteId == noteId))
        {
            Notes.Add((id, noteId, body, visibility, cause));
        }

        return Task.FromResult(new WorkItemCommandResult(id, []));
    }
}

/// <summary>Webhooks that accept automation calls.</summary>
internal sealed class FakeWebhookTargets : Noetrum.Modules.Integrations.Contracts.IWebhookTargets
{
    public static readonly Guid Active = Guid.Parse("00000000-0000-0000-0000-0000000000a1");

    public Task<IReadOnlyList<Noetrum.Modules.Integrations.Contracts.WebhookTarget>> ListAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Noetrum.Modules.Integrations.Contracts.WebhookTarget>>([new(Active, "Ops bridge", true)]);
}

/// <summary>Accepts any filter that doesn't mention <c>description</c> and finds the items it was given.</summary>
internal sealed class FakeWorkItemFinder : IWorkItemFinder
{
    public List<WorkItemMatch> Matches { get; } = [];

    public string? Validate(string filter) => filter.Contains("description", StringComparison.Ordinal) ? "Field 'description' is not queryable." : null;

    public Task<IReadOnlyList<WorkItemMatch>> FindAsync(
        IReadOnlyCollection<string> typeKeys, string filter, int limit, Guid? onlyId, WorkItemMatch? after, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<WorkItemMatch>>([.. Matches
            .Where(m => onlyId is null || m.Id == onlyId)
            .Where(m => after is null || m.UpdatedAt > after.UpdatedAt || (m.UpdatedAt == after.UpdatedAt && m.Id.CompareTo(after.Id) > 0))
            .OrderBy(m => m.UpdatedAt).ThenBy(m => m.Id)
            .Take(limit)]);
}
