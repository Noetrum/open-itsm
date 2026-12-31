using System.Text.Json.Nodes;
using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.Cmdb.Domain;

/// <summary>
/// A one-click edit for configuration items of a type and the types derived from it, such as "Retire" or "Hand to the
/// server team". Running one is an ordinary edit by the person clicking, with their permissions and the type's rules, so
/// a command grants nothing.
/// </summary>
[Audited("cmdb.command")]
public sealed class CiCommand
{
    public const int KeyMaxLength = 63;
    public const int NameMaxLength = 100;
    public const int PatchMaxLength = 4096;
    public const int MaxCount = 200;
    public const int MaxRoles = 20;
    public const int MaxOrder = 10_000;

    public CiCommand(Guid id, string key, string typeKey, string name, JsonObject patch, int order, DateTimeOffset createdAt)
    {
        Id = id;
        Key = key;
        TypeKey = typeKey;
        Name = name;
        Patch = patch;
        Order = order;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
    }

    public Guid Id { get; private init; }

    public string Key { get; private init; }

    /// <summary>Offered on items of this type and of types derived from it.</summary>
    public string TypeKey { get; private set; }

    public string Name { get; private set; }

    /// <summary>What to change: <c>status</c>, <c>ownerGroupId</c> and extension fields under <c>ext</c>. Null clears a field.</summary>
    public JsonObject Patch { get; private set; }

    /// <summary>Position among a type's commands, lowest first.</summary>
    public int Order { get; private set; }

    public bool IsActive { get; set; } = true;

    /// <summary>
    /// Keys of the roles that may see and run it; empty for everyone who can change configuration items. It limits the
    /// command, not the edit: someone who can change an item can still make the same change by hand.
    /// </summary>
    public IReadOnlyList<string> Roles { get; private set; } = [];

    public DateTimeOffset CreatedAt { get; private init; }

    public DateTimeOffset UpdatedAt { get; private set; }

    [AuditIgnore]
    public ulong Version { get; private set; }

    public void Replace(string typeKey, string name, JsonObject patch, int order, bool isActive, DateTimeOffset now) =>
        (TypeKey, Name, Patch, Order, IsActive, UpdatedAt) = (typeKey, name, patch, order, isActive, now);

    public void SetRoles(IEnumerable<string> roles) => Roles = [.. roles.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    public bool IsFor(IReadOnlyCollection<string> roleKeys) => Roles.Count == 0 || Roles.Any(roleKeys.Contains);
}
