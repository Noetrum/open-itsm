using System.Text.Json.Nodes;
using Noetrum.Authorization;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.ServiceDesk.Domain;

namespace Noetrum.Modules.ServiceDesk.Tests;

internal static class Callers
{
    public static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Like the claims resolver: every person gets Self-Service plus their mapped roles.</summary>
    public static Caller Person(string subject, RoleDefinition? role = null, params string[] groups) =>
        new(subject, false, groups.ToHashSet(StringComparer.Ordinal),
            EffectivePermissions.FromRoles(role is null ? [BuiltInRoles.SelfService] : [BuiltInRoles.SelfService, role]));

    public static Caller WithoutSubject(RoleDefinition role) =>
        new(null, false, new HashSet<string>(StringComparer.Ordinal), EffectivePermissions.FromRoles([role]));

    public static WorkItem Item(string requester = "alice", string? group = null, string? assignee = null, string createdBy = "alice")
    {
        var item = WorkItem.Create(Guid.CreateVersion7(Now), "incident", "incident", "Printer on fire", null, 3, requester, createdBy, Now, null);
        item.Assign(group, assignee);
        return item;
    }
}

internal sealed class FakeCurrentCaller : ICurrentCaller
{
    public Caller Caller { get; set; } = Caller.Anonymous;

    public ValueTask<Caller> GetAsync(CancellationToken cancellationToken) => ValueTask.FromResult(Caller);
}

/// <summary>
/// Core work item types plus <c>security_incident : incident</c>, which requires <c>ext.severity</c>
/// (mirrors what the Metadata module would return).
/// </summary>
internal sealed class FakeTypeSchemaService : ITypeSchemaService
{
    private static readonly Dictionary<string, TypeSchemaInfo> Types = new(StringComparer.Ordinal)
    {
        ["work_item"] = new("work_item", "Work Item", BaseFamily.WorkItem, true, ["work_item"], "work_item"),
        ["incident"] = new("incident", "Incident", BaseFamily.WorkItem, false, ["work_item", "incident"], "incident"),
        ["security_incident"] = new("security_incident", "Security Incident", BaseFamily.WorkItem, false, ["work_item", "incident", "security_incident"], "incident"),
        ["server"] = new("server", "Server", BaseFamily.ConfigurationItem, false, ["configuration_item", "computer", "server"], "server"),
    };

    public List<(string TypeKey, JsonObject Record, JsonObject? Previous)> Validations { get; } = [];

    public Task<TypeSchemaInfo?> GetTypeAsync(string typeKey, CancellationToken cancellationToken) =>
        Task.FromResult(Types.GetValueOrDefault(typeKey));

    public Task<IReadOnlyList<FieldError>> ValidateAsync(string typeKey, JsonObject record, JsonObject? previous, CancellationToken cancellationToken)
    {
        Validations.Add((typeKey, record, previous));
        IReadOnlyList<FieldError> errors = typeKey == "security_incident" && record["ext"]?["severity"] is null
            ? [new FieldError("ext.severity", "required", "Severity is required.")]
            : [];
        return Task.FromResult(errors);
    }
}
