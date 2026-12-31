using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.Metadata.Domain;

/// <summary>An admin-defined type deriving from a core type or another admin type.</summary>
[Audited("metadata.type")]
public sealed class TypeDefinition
{
    public TypeDefinition(Guid id, string key, string name, string? description, string parentKey, BaseFamily family, bool isAbstract)
    {
        Id = id;
        Key = key;
        Name = name;
        Description = description;
        ParentKey = parentKey;
        Family = family;
        IsAbstract = isAbstract;
    }

    public Guid Id { get; private init; }

    public string Key { get; private init; }

    public string Name { get; set; }

    public string? Description { get; set; }

    public string ParentKey { get; private init; }

    public BaseFamily Family { get; private init; }

    public bool IsAbstract { get; set; }

    /// <summary>Concurrency token (Postgres <c>xmin</c>), exposed as the type's ETag.</summary>
    [AuditIgnore]
    public ulong Version { get; private set; }
}
