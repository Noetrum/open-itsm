using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.Cmdb.Domain;

/// <summary>
/// How an integration's sync recognizes an item it hasn't linked yet (reconciliation). When an upsert by external id
/// finds nothing linked, each rule is tried in order: the rule's fields, all sent with a value, select the one item of
/// the same type with exactly those values. An unlinked item is then claimed (linked to the external id) instead of
/// a duplicate being created. Declared on a type and inherited by derived types until one declares its own.
/// </summary>
[Audited("cmdb.identification")]
public sealed class IdentificationRuleSet
{
    public const int MaxRules = 5;
    public const int MaxFieldsPerRule = 3;

    /// <summary>The item's name, matched like a field.</summary>
    public const string NameField = "name";

    private const char Separator = ',';

    public IdentificationRuleSet(Guid id, string typeKey, string[] rules, DateTimeOffset updatedAt)
    {
        Id = id;
        TypeKey = typeKey;
        Rules = rules;
        UpdatedAt = updatedAt;
    }

    public Guid Id { get; private init; }

    public string TypeKey { get; private init; }

    /// <summary>One entry per rule, its field keys joined by commas (keys never contain one).</summary>
    public string[] Rules { get; private set; }

    [AuditIgnore]
    public DateTimeOffset UpdatedAt { get; private set; }

    [AuditIgnore]
    public ulong Version { get; private set; }

    public IReadOnlyList<IReadOnlyList<string>> Parse() => [.. Rules.Select(r => (IReadOnlyList<string>)r.Split(Separator))];

    public static string[] Format(IEnumerable<IEnumerable<string>> rules) => [.. rules.Select(r => string.Join(Separator, r))];

    public void Replace(string[] rules, DateTimeOffset at) => (Rules, UpdatedAt) = (rules, at);
}
