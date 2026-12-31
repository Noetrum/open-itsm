using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.Cmdb.Domain;

/// <summary>
/// Whose value wins when several sources know the same item, highest first. Declared on a type and inherited by derived
/// types until one declares its own. It also decides who may share an item: an integration joins an item others sync
/// only when the order names all of them.
/// </summary>
[Audited("cmdb.source_precedence")]
public sealed class SourcePrecedence
{
    public const int MaxSources = 10;

    /// <summary>Edits made by people, as opposed to an integration's. It can't collide with a client id, which has a prefix.</summary>
    public const string People = "people";

    public const string ClientPrefix = "client:";

    public SourcePrecedence(Guid id, string typeKey, string[] sources, DateTimeOffset updatedAt)
    {
        Id = id;
        TypeKey = typeKey;
        Sources = sources;
        UpdatedAt = updatedAt;
    }

    public Guid Id { get; private init; }

    public string TypeKey { get; private init; }

    /// <summary><see cref="People"/> or <c>client:&lt;client id&gt;</c>, highest first.</summary>
    public string[] Sources { get; private set; }

    [AuditIgnore]
    public DateTimeOffset UpdatedAt { get; private set; }

    [AuditIgnore]
    public ulong Version { get; private set; }

    public static string Client(string clientId) => ClientPrefix + clientId;

    public void Replace(string[] sources, DateTimeOffset at) => (Sources, UpdatedAt) = (sources, at);
}
