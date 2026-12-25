using System.Text.Json.Nodes;
using Noetrum.Modules.Metadata.Rules;

namespace Noetrum.Modules.Metadata.Application;

/// <summary>Public face of the Metadata module for other modules (see <see cref="ITypeSchemaService"/>).</summary>
internal sealed class TypeSchemaService(TypeRegistry registry, RuleEngine rules) : ITypeSchemaService
{
    public async Task<TypeSchemaInfo?> GetTypeAsync(string typeKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(typeKey);

        var hierarchy = await registry.GetAsync(cancellationToken);
        if (!hierarchy.TryGet(typeKey, out var node))
        {
            return null;
        }

        var lineage = hierarchy.Lineage(typeKey);
        var coreTypeKey = lineage.Last(key => hierarchy.TryGet(key, out var ancestor) && ancestor.IsCore);
        return new TypeSchemaInfo(node.Key, node.Name, node.Family, node.IsAbstract, lineage, coreTypeKey);
    }

    public async Task<PreparedRecord> PrepareAsync(string typeKey, JsonObject record, JsonObject? previous, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(typeKey);
        ArgumentNullException.ThrowIfNull(record);

        var hierarchy = await registry.GetAsync(cancellationToken);
        if (!hierarchy.TryResolve(typeKey, out var resolved))
        {
            // Callers look the type up first; reaching here means it was deleted in between. Fail closed.
            return new PreparedRecord(record, [new FieldError("typeKey", "unknown_type", $"Type '{typeKey}' does not exist.")], []);
        }

        return rules.Prepare(resolved, record, previous);
    }

    public async Task<LifecycleInfo?> GetLifecycleAsync(string typeKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(typeKey);

        var hierarchy = await registry.GetAsync(cancellationToken);
        if (!hierarchy.TryResolve(typeKey, out var resolved) || resolved.Lifecycle is not { } lifecycle)
        {
            return null;
        }

        // Lifecycle lists are validated to have a category on every value; an uncategorised one (only possible
        // through a direct database edit) is left out, so it can't be entered.
        return new LifecycleInfo(
            lifecycle.InitialStatus,
            [.. lifecycle.Statuses.Values
                .Select(v => v.StateCategory is { } category ? new StatusInfo(v.Key, v.Label, category, v.IsActive) : null)
                .OfType<StatusInfo>()],
            lifecycle.Transitions);
    }
}
