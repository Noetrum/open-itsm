using System.Data.Common;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.Cmdb.Domain;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Persistence;
using Noetrum.SharedKernel.Concurrency;
using Noetrum.SharedKernel.Domain;
using Npgsql;

namespace Noetrum.Modules.Cmdb.Application;

/// <summary>A type's effective identification rules.</summary>
/// <param name="DeclaredOn">The type that declares them (this type or an ancestor), or null when no type in the lineage does.</param>
/// <param name="Rules">Tried in order; each is the fields (<c>name</c> or extension field keys) that must all match.</param>
public sealed record IdentificationRulesDto(string TypeKey, string? DeclaredOn, IReadOnlyList<IReadOnlyList<string>> Rules, DateTimeOffset? UpdatedAt);

/// <param name="Version">Set only when the rules are declared on this type.</param>
public sealed record VersionedIdentificationRules(IdentificationRulesDto Rules, ulong? Version);

/// <param name="Rules">Up to 5 rules of 1-3 fields each. An empty list turns matching off for the type and the types derived from it.</param>
public sealed record SetIdentificationRulesRequest(IReadOnlyList<IReadOnlyList<string>?>? Rules);

/// <summary>Identification rules (reconciliation): admin-declared fields that let a sync recognize items it hasn't linked yet.</summary>
public sealed partial class CmdbService
{
    /// <summary>Every type that declares its own rules.</summary>
    public async Task<IReadOnlyList<IdentificationRulesDto>> ListIdentificationRulesAsync(CancellationToken cancellationToken)
    {
        var sets = await db.IdentificationRules.AsNoTracking().OrderBy(r => r.TypeKey).ToListAsync(cancellationToken);
        return [.. sets.Select(s => new IdentificationRulesDto(s.TypeKey, s.TypeKey, s.Parse(), s.UpdatedAt))];
    }

    public async Task<CmdbResult<VersionedIdentificationRules>> GetIdentificationRulesAsync(string typeKey, CancellationToken cancellationToken)
    {
        if (await CiTypeAsync(typeKey, cancellationToken) is not { } type)
        {
            return TypeNotFound(typeKey);
        }

        var sets = await db.IdentificationRules.AsNoTracking().Where(r => type.Lineage.Contains(r.TypeKey)).ToListAsync(cancellationToken);
        var effective = Nearest(type, sets);
        return effective is null
            ? new VersionedIdentificationRules(new IdentificationRulesDto(type.Key, null, [], null), null)
            : new VersionedIdentificationRules(
                new IdentificationRulesDto(type.Key, effective.TypeKey, effective.Parse(), effective.UpdatedAt),
                effective.TypeKey == type.Key ? effective.Version : null);
    }

    /// <summary>Declares the type's own rules, or replaces them (then <paramref name="ifMatch"/> is required).</summary>
    public async Task<CmdbResult<VersionedIdentificationRules>> SetIdentificationRulesAsync(
        string typeKey, SetIdentificationRulesRequest request, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await RefuseIntegrationsAsync(cancellationToken) is { } refused)
        {
            return refused;
        }

        if (await CiTypeAsync(typeKey, cancellationToken) is not { } type)
        {
            return TypeNotFound(typeKey);
        }

        var fields = await catalog.GetFieldsAsync(type.Key, cancellationToken) ?? [];
        var known = fields.Where(f => IdentifyingFieldTypes.Contains(f.Type) && f.Key != IdentificationRuleSet.NameField)
            .Select(f => f.Key).Append(IdentificationRuleSet.NameField).ToHashSet(StringComparer.Ordinal);
        if (ValidateRules(request.Rules, known) is { } invalid)
        {
            return invalid;
        }

        var rules = IdentificationRuleSet.Format(request.Rules!.Select(r => r!));
        var now = timeProvider.GetUtcNow();
        var existing = await db.IdentificationRules.SingleOrDefaultAsync(r => r.TypeKey == type.Key, cancellationToken);
        if (existing is null)
        {
            if (!string.IsNullOrWhiteSpace(ifMatch))
            {
                return CmdbError.PreconditionFailedBecause($"'{type.Key}' declares no identification rules yet, so If-Match can't match.");
            }

            existing = new IdentificationRuleSet(OrderedIds.Next(now), type.Key, rules, now);
            db.IdentificationRules.Add(existing);
        }
        else if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return CmdbError.PreconditionRequired;
        }
        else if (!EntityTag.TryParse(ifMatch, out var expected) || expected != existing.Version)
        {
            return CmdbError.PreconditionFailed;
        }
        else
        {
            existing.Replace(rules, now);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return CmdbError.PreconditionFailed;
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            // Another admin declared them at the same moment.
            return CmdbError.PreconditionFailed;
        }

        LogIdentificationRulesSet(logger, type.Key, rules.Length);
        return new VersionedIdentificationRules(new IdentificationRulesDto(type.Key, type.Key, existing.Parse(), existing.UpdatedAt), existing.Version);
    }

    /// <summary>Removes the type's own rules, so it inherits its ancestors' again.</summary>
    public async Task<CmdbResult<bool>> DeleteIdentificationRulesAsync(string typeKey, string? ifMatch, CancellationToken cancellationToken)
    {
        if (await RefuseIntegrationsAsync(cancellationToken) is { } refused)
        {
            return refused;
        }

        // The type's canonical key when it exists; rules of a type deleted since are still removable by the key sent.
        typeKey = (await CiTypeAsync(typeKey, cancellationToken))?.Key ?? typeKey;
        var existing = await db.IdentificationRules.SingleOrDefaultAsync(r => r.TypeKey == typeKey, cancellationToken);
        if (existing is null)
        {
            return CmdbError.Of(CmdbErrorKind.NotFound, $"'{typeKey}' declares no identification rules.");
        }

        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return CmdbError.PreconditionRequired;
        }

        if (!EntityTag.TryParse(ifMatch, out var expected) || expected != existing.Version)
        {
            return CmdbError.PreconditionFailed;
        }

        db.IdentificationRules.Remove(existing);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return CmdbError.PreconditionFailed;
        }

        LogIdentificationRulesRemoved(logger, typeKey);
        return true;
    }

    internal static CmdbError? ValidateRules(IReadOnlyList<IReadOnlyList<string>?>? rules, IReadOnlySet<string> known)
    {
        if (rules is null)
        {
            return CmdbError.Invalid("rules", "Send the rules, or an empty list to turn matching off.");
        }

        if (rules.Count > IdentificationRuleSet.MaxRules)
        {
            return CmdbError.Invalid("rules", $"A type can have at most {IdentificationRuleSet.MaxRules} identification rules.");
        }

        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < rules.Count; i++)
        {
            var path = $"rules[{i}]";
            if (rules[i] is not { Count: > 0 and <= IdentificationRuleSet.MaxFieldsPerRule } rule)
            {
                Add(errors, path, $"A rule has 1-{IdentificationRuleSet.MaxFieldsPerRule} fields.");
                continue;
            }

            if (rule.Any(f => f is null) || rule.Distinct(StringComparer.Ordinal).Count() != rule.Count)
            {
                Add(errors, path, "A rule names each field once.");
                continue;
            }

            if (rule.FirstOrDefault(f => !known.Contains(f)) is { } unknown)
            {
                Add(errors, path, $"'{unknown}' can't identify items of this type. Use name or the key of a text, number, choice or reference field.");
                continue;
            }

            // The same fields in another order would never match anything the first didn't.
            if (!seen.Add(string.Join(',', rule.Order(StringComparer.Ordinal))))
            {
                Add(errors, path, "Another rule already uses these fields.");
            }
        }

        return errors.Count > 0 ? CmdbError.Invalid(errors) : null;
    }

    /// <summary>
    /// Finds the item of the request's type that the effective identification rules select and the caller may link, locking it for
    /// the caller's transaction. Returns neither when no rule applies or matches, so the caller creates a new item.
    /// A rule that matches several items, or an item linked to integrations the type's order doesn't let share it, is a conflict: claiming the wrong item or
    /// another integration's item would silently merge two things.
    /// </summary>
    /// <returns><c>Raced</c> when a concurrent upsert of the same external id claimed the item first: retry as an update.</returns>
    private async Task<(ConfigurationItem? Item, CmdbError? Error, bool Raced)> IdentifyAsync(
        string source, string externalId, CreateConfigurationItemRequest request, CancellationToken cancellationToken)
    {
        if (request.TypeKey is not { } typeKey || await CiTypeAsync(typeKey, cancellationToken) is not { IsAbstract: false } type)
        {
            return (null, null, false);
        }

        var sets = await db.IdentificationRules.AsNoTracking().Where(r => type.Lineage.Contains(r.TypeKey)).ToListAsync(cancellationToken);
        if (Nearest(type, sets) is not { } set)
        {
            return (null, null, false);
        }

        // Stored items went through the type's rules (defaults, derived fields), so compare against what this request
        // becomes after them too. An invalid request matches nothing; creating it then reports why.
        var prepared = await schemas.PrepareAsync(type.Key, new JsonObject
        {
            ["typeKey"] = type.Key,
            ["name"] = request.Name?.Trim(),
            ["description"] = request.Description,
            ["status"] = (request.Status ?? CiStatus.Active).ToString(),
            ["ownerGroupId"] = request.OwnerGroupId?.ToString(),
            ["ext"] = request.Ext?.DeepClone() ?? new JsonObject(),
        }, previous: null, cancellationToken);
        if (!prepared.IsValid)
        {
            return (null, null, false);
        }

        var compared = request with { Ext = prepared.Record["ext"] as JsonObject ?? [] };
        var textFields = (await catalog.GetFieldsAsync(type.Key, cancellationToken) ?? [])
            .Where(f => f.Type == "Text").Select(f => f.Key).ToHashSet(StringComparer.Ordinal);
        // Row locks can't hold back a new item nobody has made yet: two integrations finding the same new device at once
        // would each create it. So first syncs of a type's items take turns, until the caller's transaction ends.
        await db.Database.AcquireTransactionLockAsync("cmdb.identify", type.Key, cancellationToken);
        var rules = set.Parse();
        for (var i = 0; i < rules.Count; i++)
        {
            if (ProbeFor(rules[i], compared, textFields) is not { } probe)
            {
                continue;
            }

            // FOR UPDATE queues a concurrent sync claiming the same item; it then sees the link and conflicts.
            var (sql, parameters) = db.Database.IsSqlServer() ? SqlServerProbeSql(type.Key, probe) : ProbeSql(type.Key, probe);
            var matches = await db.Items.FromSqlRaw(sql, parameters).ToListAsync(cancellationToken);
            var fields = string.Join(", ", rules[i]);
            if (matches is [var only])
            {
                // Read under the lock taken above, so a link made while waiting for it is seen.
                await db.Entry(only).Collection(m => m.Sources).LoadAsync(cancellationToken);
            }

            switch (matches)
            {
                case []:
                    continue;
                case [var item] when item.Sources.Count == 0:
                    LogIdentified(logger, item.Id, i, source);
                    return (item, null, false);
                case [var item] when item.SourceOf(source) is { } link && link.ExternalId == externalId:
                    return (null, null, true);
                case [var item] when item.SourceOf(source) is { } link:
                    LogIdentifyConflict(logger, i, source);
                    return (null, CmdbError.Conflict($"Identification rule {i + 1} ({fields}) matches an item already linked to your external id '{link.ExternalId}'."), false);
                case [var item] when MayJoin(item, source, await EffectiveOrderAsync(type, cancellationToken)):
                    LogIdentified(logger, item.Id, i, source);
                    return (item, null, false);
                case [_]:
                    LogIdentifyConflict(logger, i, source);
                    return (null, CmdbError.Conflict($"Identification rule {i + 1} ({fields}) matches an item another integration syncs, so it can't be linked to this one. An order of precedence naming both would let them share it."), false);
                default:
                    LogIdentifyConflict(logger, i, source);
                    return (null, CmdbError.Conflict($"Identification rule {i + 1} ({fields}) matches more than one {type.Key}. Link the right one by hand or make the rules stricter."), false);
            }
        }

        return (null, null, false);
    }

    /// <summary>What a rule compares: exact values (matched by containment), text values and the name (both matched trimmed and case-insensitively).</summary>
    internal sealed record Probe(JsonObject Ext, IReadOnlyDictionary<string, string> Text, string? Name);

    /// <summary>The values the rule compares, or null when the request leaves any of them out (then the rule is skipped).</summary>
    internal static Probe? ProbeFor(IReadOnlyList<string> rule, CreateConfigurationItemRequest request, IReadOnlySet<string> textFields)
    {
        var ext = new JsonObject();
        var text = new Dictionary<string, string>(StringComparer.Ordinal);
        string? name = null;
        foreach (var field in rule)
        {
            if (field == IdentificationRuleSet.NameField)
            {
                name = request.Name?.Trim();
                if (string.IsNullOrEmpty(name))
                {
                    return null;
                }

                continue;
            }

            // Only scalars identify an item: an empty string, a list or an object matches too loosely (containment).
            if (request.Ext?[field] is not JsonValue value
                || value.GetValueKind() is not (JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
                || (value.GetValueKind() == JsonValueKind.String && string.IsNullOrWhiteSpace(value.GetValue<string>())))
            {
                return null;
            }

            if (textFields.Contains(field) && value.GetValueKind() == JsonValueKind.String)
            {
                // Trimmed exactly as the SQL trims stored values, so a value that matches itself always does.
                text[field] = value.GetValue<string>().Trim(TrimmedChars);
            }
            else
            {
                ext[field] = value.DeepClone();
            }
        }

        return new Probe(ext, text, name);
    }

    /// <summary>Whitespace trimmed from text values on both sides before comparing (stored values in SQL, sent ones here).</summary>
    private const string TrimmedWhitespace = " \t\r\n";

    private static readonly char[] TrimmedChars = [.. TrimmedWhitespace];

    /// <summary>The probe as parameterized SQL: field names and values are always parameters, never SQL text.</summary>
    internal static (string Sql, DbParameter[] Parameters) ProbeSql(string typeKey, Probe probe)
    {
        var sql = new StringBuilder("SELECT i.*, i.xmin FROM cmdb.configuration_items i WHERE i.type_key = @type");
        var parameters = new List<NpgsqlParameter> { new("type", typeKey), new("ws", TrimmedWhitespace) };
        if (probe.Ext.Count > 0)
        {
            sql.Append(" AND i.ext @> @ext::jsonb");
            parameters.Add(new("ext", probe.Ext.ToJsonString()));
        }

        var n = 0;
        foreach (var (field, value) in probe.Text.OrderBy(t => t.Key, StringComparer.Ordinal))
        {
            sql.Append(CultureInfo.InvariantCulture, $" AND lower(btrim(i.ext ->> @f{n}, @ws)) = lower(@v{n})");
            parameters.Add(new($"f{n}", field));
            parameters.Add(new($"v{n}", value));
            n++;
        }

        if (probe.Name is { } name)
        {
            sql.Append(" AND lower(btrim(i.name, @ws)) = lower(@name)");
            parameters.Add(new("name", name));
        }

        sql.Append(" ORDER BY i.id LIMIT 2 FOR UPDATE");
        return (sql.ToString(), [.. parameters]);
    }

    /// <summary>The same for SQL Server, whose <c>json_matches</c> function stands in for containment.</summary>
    internal static (string Sql, DbParameter[] Parameters) SqlServerProbeSql(string typeKey, Probe probe)
    {
        var sql = new StringBuilder("SELECT TOP (2) i.* FROM cmdb.configuration_items AS i WITH (UPDLOCK, ROWLOCK) WHERE i.type_key = @type");
        var parameters = new List<DbParameter> { new SqlParameter("type", typeKey), new SqlParameter("ws", TrimmedWhitespace) };
        var n = 0;
        foreach (var (field, value) in probe.Ext)
        {
            sql.Append(CultureInfo.InvariantCulture, $" AND outbox.json_matches(i.ext, @e{n}) = 1");
            parameters.Add(new SqlParameter($"e{n}", new JsonObject { ["key"] = field, ["op"] = "is", ["v"] = value?.DeepClone() }.ToJsonString()));
            n++;
        }

        n = 0;
        foreach (var (field, value) in probe.Text.OrderBy(t => t.Key, StringComparer.Ordinal))
        {
            sql.Append(CultureInfo.InvariantCulture, $" AND LOWER(TRIM(@ws FROM JSON_VALUE(i.ext, @f{n}))) = LOWER(@v{n})");
            parameters.Add(new SqlParameter($"f{n}", $"$.{JsonSerializer.Serialize(field)}"));
            parameters.Add(new SqlParameter($"v{n}", value));
            n++;
        }

        if (probe.Name is { } name)
        {
            sql.Append(" AND LOWER(TRIM(@ws FROM i.name)) = LOWER(@name)");
            parameters.Add(new SqlParameter("name", name));
        }

        sql.Append(" ORDER BY i.id");
        return (sql.ToString(), [.. parameters]);
    }

    /// <summary>The rule set declared nearest the type in its lineage (its own, else its closest ancestor's).</summary>
    private static IdentificationRuleSet? Nearest(TypeSchemaInfo type, IReadOnlyList<IdentificationRuleSet> sets) => Nearest(type, sets, s => s.TypeKey);

    private static T? Nearest<T>(TypeSchemaInfo type, IReadOnlyList<T> sets, Func<T, string> typeKeyOf)
        where T : class
    {
        for (var i = type.Lineage.Count - 1; i >= 0; i--)
        {
            if (sets.FirstOrDefault(s => typeKeyOf(s) == type.Lineage[i]) is { } set)
            {
                return set;
            }
        }

        return null;
    }

    /// <summary>
    /// Field types whose values single out one item. Booleans, dates, people, groups and multi-choice fields would match
    /// many items (refusing every sync) or never match a scalar.
    /// </summary>
    private static readonly HashSet<string> IdentifyingFieldTypes = new(["Text", "WholeNumber", "Number", "Choice", "Reference"], StringComparer.Ordinal);

    /// <summary>
    /// Integrations hold cmdb.manage to sync, but rules and orders decide which items and fields a sync may take over, so only people set them.
    /// </summary>
    private async Task<CmdbError?> RefuseIntegrationsAsync(CancellationToken cancellationToken) =>
        (await currentCaller.GetAsync(cancellationToken)).IsServicePrincipal
            ? CmdbError.Forbidden("Identification rules and orders of precedence are managed by people, not integrations.")
            : null;

    private async Task<TypeSchemaInfo?> CiTypeAsync(string typeKey, CancellationToken cancellationToken) =>
        await schemas.GetTypeAsync(typeKey, cancellationToken) is { Family: BaseFamily.ConfigurationItem } type ? type : null;

    private static CmdbError TypeNotFound(string typeKey) => CmdbError.Of(CmdbErrorKind.NotFound, $"There is no configuration item type '{typeKey}'.");

    [LoggerMessage(EventId = 12040, Level = LogLevel.Information, Message = "Identification rules of {TypeKey} set: {Count} rules")]
    private static partial void LogIdentificationRulesSet(ILogger logger, string typeKey, int count);

    [LoggerMessage(EventId = 12041, Level = LogLevel.Information, Message = "Identification rules of {TypeKey} removed")]
    private static partial void LogIdentificationRulesRemoved(ILogger logger, string typeKey);

    [LoggerMessage(EventId = 12042, Level = LogLevel.Information, Message = "Identification rule {Rule} matched configuration item {ItemId} for {Source}")]
    private static partial void LogIdentified(ILogger logger, Guid itemId, int rule, string source);

    [LoggerMessage(EventId = 12043, Level = LogLevel.Warning, Message = "Identification rule {Rule} matched an item {Source} can't claim")]
    private static partial void LogIdentifyConflict(ILogger logger, int rule, string source);
}
