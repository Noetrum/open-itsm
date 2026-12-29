using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Modules.Cmdb.Domain;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.SharedKernel.Concurrency;
using Noetrum.SharedKernel.Domain;
using Npgsql;

namespace Noetrum.Modules.Cmdb.Application;

/// <summary>A type's effective order of precedence.</summary>
/// <param name="DeclaredOn">The type that declares it (this type or an ancestor), or null when no type in the lineage does.</param>
/// <param name="Sources">Highest first: <c>people</c>, or <c>client:&lt;client id&gt;</c> for an integration.</param>
public sealed record SourcePrecedenceDto(string TypeKey, string? DeclaredOn, IReadOnlyList<string> Sources, DateTimeOffset? UpdatedAt);

/// <param name="Version">Set only when the order is declared on this type.</param>
public sealed record VersionedSourcePrecedence(SourcePrecedenceDto Precedence, uint? Version);

/// <param name="Sources">
/// Up to 10, highest first: <c>people</c>, or <c>client:&lt;client id&gt;</c> for an integration. An empty list means no order for the type
/// and the types derived from it.
/// </param>
public sealed record SetSourcePrecedenceRequest(IReadOnlyList<string?>? Sources);

/// <summary>Source precedence (reconciliation): which integrations may share an item, and whose values win.</summary>
public sealed partial class CmdbService
{
    /// <summary>Orders read in this request, by type: a batch asks for the same few again and again.</summary>
    private readonly Dictionary<string, IReadOnlyList<string>> _orders = new(StringComparer.Ordinal);

    /// <summary>Every type that declares its own order.</summary>
    public async Task<IReadOnlyList<SourcePrecedenceDto>> ListSourcePrecedenceAsync(CancellationToken cancellationToken) =>
        await db.SourcePrecedence.AsNoTracking().OrderBy(p => p.TypeKey)
            .Select(p => new SourcePrecedenceDto(p.TypeKey, p.TypeKey, p.Sources, p.UpdatedAt))
            .ToListAsync(cancellationToken);

    /// <summary>The client ids of the integrations that sync at least one item, to choose from.</summary>
    public async Task<IReadOnlyList<string>> ListSourcesAsync(CancellationToken cancellationToken) =>
        await db.ItemSources.AsNoTracking().Select(s => s.Source).Distinct().OrderBy(s => s).ToListAsync(cancellationToken);

    public async Task<CmdbResult<VersionedSourcePrecedence>> GetSourcePrecedenceAsync(string typeKey, CancellationToken cancellationToken)
    {
        if (await CiTypeAsync(typeKey, cancellationToken) is not { } type)
        {
            return TypeNotFound(typeKey);
        }

        return await EffectivePrecedenceAsync(type, cancellationToken) is { } effective
            ? new VersionedSourcePrecedence(
                new SourcePrecedenceDto(type.Key, effective.TypeKey, effective.Sources, effective.UpdatedAt),
                effective.TypeKey == type.Key ? effective.Version : null)
            : new VersionedSourcePrecedence(new SourcePrecedenceDto(type.Key, null, [], null), null);
    }

    /// <summary>Declares the type's own order, or replaces it (then <paramref name="ifMatch"/> is required).</summary>
    public async Task<CmdbResult<VersionedSourcePrecedence>> SetSourcePrecedenceAsync(
        string typeKey, SetSourcePrecedenceRequest request, string? ifMatch, CancellationToken cancellationToken)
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

        var (sources, invalid) = ReadOrder(request.Sources);
        if (sources is null)
        {
            return invalid!;
        }

        var now = timeProvider.GetUtcNow();
        var existing = await db.SourcePrecedence.SingleOrDefaultAsync(p => p.TypeKey == type.Key, cancellationToken);
        if (existing is null)
        {
            if (!string.IsNullOrWhiteSpace(ifMatch))
            {
                return CmdbError.PreconditionFailedBecause($"'{type.Key}' declares no order of precedence yet, so If-Match can't match.");
            }

            existing = new SourcePrecedence(OrderedIds.Next(now), type.Key, sources, now);
            db.SourcePrecedence.Add(existing);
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
            existing.Replace(sources, now);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return CmdbError.PreconditionFailed;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Another admin declared it at the same moment.
            return CmdbError.PreconditionFailed;
        }

        LogPrecedenceSet(logger, type.Key, sources.Length);
        return new VersionedSourcePrecedence(new SourcePrecedenceDto(type.Key, type.Key, existing.Sources, existing.UpdatedAt), existing.Version);
    }

    /// <summary>Removes the type's own order, so it inherits its ancestors' again.</summary>
    public async Task<CmdbResult<bool>> DeleteSourcePrecedenceAsync(string typeKey, string? ifMatch, CancellationToken cancellationToken)
    {
        if (await RefuseIntegrationsAsync(cancellationToken) is { } refused)
        {
            return refused;
        }

        // The type's canonical key when it exists; the order of a type deleted since is still removable by the key sent.
        typeKey = (await CiTypeAsync(typeKey, cancellationToken))?.Key ?? typeKey;
        var existing = await db.SourcePrecedence.SingleOrDefaultAsync(p => p.TypeKey == typeKey, cancellationToken);
        if (existing is null)
        {
            return CmdbError.Of(CmdbErrorKind.NotFound, $"'{typeKey}' declares no order of precedence.");
        }

        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return CmdbError.PreconditionRequired;
        }

        if (!EntityTag.TryParse(ifMatch, out var expected) || expected != existing.Version)
        {
            return CmdbError.PreconditionFailed;
        }

        db.SourcePrecedence.Remove(existing);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return CmdbError.PreconditionFailed;
        }

        LogPrecedenceRemoved(logger, typeKey);
        return true;
    }

    /// <summary>
    /// The order as stored: client ids are spelled as callers' are, so they compare equal. Whether an integration exists
    /// isn't checked, as this module can't know; an id nobody has only means that nobody gets that place.
    /// </summary>
    internal static (string[]? Sources, CmdbError? Error) ReadOrder(IReadOnlyList<string?>? sources)
    {
        if (sources is null)
        {
            return (null, CmdbError.Invalid("sources", "Send the sources, or an empty list for no order."));
        }

        if (sources.Count > SourcePrecedence.MaxSources)
        {
            return (null, CmdbError.Invalid("sources", $"An order can have at most {SourcePrecedence.MaxSources} sources."));
        }

        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var order = new List<string>(sources.Count);
        for (var i = 0; i < sources.Count; i++)
        {
            var source = sources[i];
            if (source != SourcePrecedence.People)
            {
                var clientId = source?.StartsWith(SourcePrecedence.ClientPrefix, StringComparison.Ordinal) == true
                    ? ServicePrincipals.NormalizeClientId(source[SourcePrecedence.ClientPrefix.Length..])
                    : string.Empty;
                if (clientId.Length is 0 or > ConfigurationItem.ExternalSourceMaxLength || clientId.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
                {
                    Add(errors, $"sources[{i}]", $"Use '{SourcePrecedence.People}', or '{SourcePrecedence.ClientPrefix}' followed by an integration's client id.");
                    continue;
                }

                source = SourcePrecedence.Client(clientId);
            }

            if (order.Contains(source, StringComparer.Ordinal))
            {
                Add(errors, $"sources[{i}]", "Each source can appear once.");
                continue;
            }

            order.Add(source);
        }

        return errors.Count > 0 ? (null, CmdbError.Invalid(errors)) : ([.. order], null);
    }

    /// <summary>An integration may join an item others sync only when the type's order names it and every one of them.</summary>
    private static bool MayJoin(ConfigurationItem item, string source, IReadOnlyList<string> order) =>
        item.Sources.Select(s => s.Source).Append(source).All(s => order.Contains(SourcePrecedence.Client(s), StringComparer.Ordinal));

    private async Task<SourcePrecedence?> EffectivePrecedenceAsync(TypeSchemaInfo type, CancellationToken cancellationToken)
    {
        var declared = await db.SourcePrecedence.AsNoTracking().Where(p => type.Lineage.Contains(p.TypeKey)).ToListAsync(cancellationToken);
        return Nearest(type, declared, p => p.TypeKey);
    }

    private async Task<IReadOnlyList<string>> EffectiveOrderAsync(TypeSchemaInfo type, CancellationToken cancellationToken)
    {
        if (!_orders.TryGetValue(type.Key, out var order))
        {
            _orders[type.Key] = order = (await EffectivePrecedenceAsync(type, cancellationToken))?.Sources ?? [];
        }

        return order;
    }

    /// <summary>The order that applies to an edit of the item; not looked up when every field is the writer's own.</summary>
    private async Task<IReadOnlyList<string>> OrderForAsync(ConfigurationItem item, string writer, CancellationToken cancellationToken) =>
        writer != SourcePrecedence.People
        && item.FieldSources.Any(p => (string?)p.Value != writer)
        && await CiTypeAsync(item.TypeKey, cancellationToken) is { } type
            ? await EffectiveOrderAsync(type, cancellationToken)
            : [];

    /// <summary>Whom the caller's edits belong to.</summary>
    private async Task<string> WriterAsync(CancellationToken cancellationToken) =>
        await currentCaller.GetAsync(cancellationToken) is { IsServicePrincipal: true } caller ? SourcePrecedence.Client(caller.ClientId ?? string.Empty) : SourcePrecedence.People;

    private static string? ClientIdOf(string writer) =>
        writer.StartsWith(SourcePrecedence.ClientPrefix, StringComparison.Ordinal) ? writer[SourcePrecedence.ClientPrefix.Length..] : null;

    [LoggerMessage(EventId = 12060, Level = LogLevel.Information, Message = "Order of precedence of {TypeKey} set: {Count} sources")]
    private static partial void LogPrecedenceSet(ILogger logger, string typeKey, int count);

    [LoggerMessage(EventId = 12061, Level = LogLevel.Information, Message = "Order of precedence of {TypeKey} removed")]
    private static partial void LogPrecedenceRemoved(ILogger logger, string typeKey);

    [LoggerMessage(EventId = 12062, Level = LogLevel.Debug, Message = "Kept fields of configuration item {ItemId} that {Writer} may not change: {Fields}")]
    private static partial void LogWithheld(ILogger logger, Guid itemId, string writer, string fields);
}
