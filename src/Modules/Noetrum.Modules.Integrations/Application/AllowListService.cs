using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Authorization;
using Noetrum.Modules.Integrations.Data;
using Noetrum.Modules.Integrations.Domain;
using Npgsql;

namespace Noetrum.Modules.Integrations.Application;

/// <summary>
/// Manages the browser origin list (CORS) and per-client network lists. Guardrails on top of the
/// <c>integrations.manage</c> permission:
/// <list type="bullet">
/// <item>Origins are exact and HTTPS (loopback HTTP only when explicitly enabled for development).</item>
/// <item>An integration can't change its own network list, so a leaked credential can't widen itself.</item>
/// <item>Every change is audited and applies to this instance immediately.</item>
/// </list>
/// </summary>
public sealed class AllowListService(
    IntegrationsDbContext db,
    AllowListCache cache,
    IHttpContextAccessor httpContextAccessor,
    IOptionsMonitor<SecurityOptions> securityOptions,
    IOptionsMonitor<IntegrationsOptions> options,
    TimeProvider timeProvider,
    ILogger<AllowListService> logger)
{
    public const int MaxOrigins = 100;
    public const int MaxNetworksPerClient = 50;

    public async Task<IReadOnlyList<AllowedOriginDto>> ListOriginsAsync(CancellationToken cancellationToken) =>
        await db.AllowedOrigins.AsNoTracking()
            .OrderBy(o => o.Origin)
            .Select(o => new AllowedOriginDto(o.Id, o.Origin, o.Description, o.CreatedAt))
            .ToListAsync(cancellationToken);

    public async Task<IntegrationsResult<AllowedOriginDto>> AddOriginAsync(AddAllowedOriginRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!AllowListRules.TryNormalizeOrigin(request.Origin, options.CurrentValue.AllowInsecureLoopbackOrigins, out var origin, out var error))
        {
            return IntegrationsError.Invalid("origin", error);
        }

        if (ValidateDescription(request.Description, AllowedOrigin.DescriptionMaxLength) is { } descriptionError)
        {
            return descriptionError;
        }

        if (await db.AllowedOrigins.AnyAsync(o => o.Origin == origin, cancellationToken))
        {
            return IntegrationsError.Conflict($"{origin} is already allowed.");
        }

        if (await db.AllowedOrigins.CountAsync(cancellationToken) >= MaxOrigins)
        {
            return IntegrationsError.Invalid("origin", $"At most {MaxOrigins} origins can be allowed.");
        }

        var entity = new AllowedOrigin(Guid.CreateVersion7(timeProvider.GetUtcNow()), origin, request.Description?.Trim() ?? string.Empty, timeProvider.GetUtcNow());
        db.AllowedOrigins.Add(entity);
        if (!await TrySaveAsync(cancellationToken))
        {
            return IntegrationsError.Conflict($"{origin} is already allowed.");
        }

        Log.OriginChanged(logger, origin, "allowed");
        return ToDto(entity);
    }

    public async Task<IntegrationsResult<bool>> RemoveOriginAsync(Guid id, CancellationToken cancellationToken)
    {
        if (await db.AllowedOrigins.FirstOrDefaultAsync(o => o.Id == id, cancellationToken) is not { } entity)
        {
            return IntegrationsError.NotFound($"Allowed origin {id} not found.");
        }

        db.AllowedOrigins.Remove(entity);
        await db.SaveChangesAsync(cancellationToken);
        cache.Invalidate();
        Log.OriginChanged(logger, entity.Origin, "removed");
        return true;
    }

    public async Task<IntegrationsResult<IReadOnlyList<AllowedNetworkDto>>> ListNetworksAsync(string? clientId, CancellationToken cancellationToken)
    {
        var query = db.AllowedNetworks.AsNoTracking();
        if (clientId is not null)
        {
            if (!AllowListRules.TryNormalizeClientId(clientId, out var normalized, out var error))
            {
                return IntegrationsError.Invalid("clientId", error);
            }

            query = query.Where(n => n.ClientId == normalized);
        }

        return await query
            .OrderBy(n => n.ClientId).ThenBy(n => n.Network)
            .Select(n => new AllowedNetworkDto(n.Id, n.ClientId, n.Network, n.Description, n.CreatedAt))
            .ToListAsync(cancellationToken);
    }

    public async Task<IntegrationsResult<AllowedNetworkDto>> AddNetworkAsync(AddAllowedNetworkRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!AllowListRules.TryNormalizeClientId(request.ClientId, out var clientId, out var clientError))
        {
            return IntegrationsError.Invalid("clientId", clientError);
        }

        if (!AllowListRules.TryNormalizeNetwork(request.Network, out var network, out var networkError))
        {
            return IntegrationsError.Invalid("network", networkError);
        }

        if (ValidateDescription(request.Description, AllowedNetwork.DescriptionMaxLength) is { } descriptionError)
        {
            return descriptionError;
        }

        if (SelfChangeError(clientId) is { } selfError)
        {
            return selfError;
        }

        var cidr = network.ToString();
        if (await db.AllowedNetworks.AnyAsync(n => n.ClientId == clientId && n.Network == cidr, cancellationToken))
        {
            return IntegrationsError.Conflict($"{cidr} is already allowed for {clientId}.");
        }

        if (await db.AllowedNetworks.CountAsync(n => n.ClientId == clientId, cancellationToken) >= MaxNetworksPerClient)
        {
            return IntegrationsError.Invalid("network", $"At most {MaxNetworksPerClient} networks can be allowed per client.");
        }

        var entity = new AllowedNetwork(Guid.CreateVersion7(timeProvider.GetUtcNow()), clientId, cidr, request.Description?.Trim() ?? string.Empty, timeProvider.GetUtcNow());
        db.AllowedNetworks.Add(entity);
        if (!await TrySaveAsync(cancellationToken))
        {
            return IntegrationsError.Conflict($"{cidr} is already allowed for {clientId}.");
        }

        Log.NetworkChanged(logger, clientId, cidr, "allowed");
        if (network.PrefixLength == 0)
        {
            Log.NetworkAllowsAnyAddress(logger, clientId, cidr);
        }

        return ToDto(entity);
    }

    public async Task<IntegrationsResult<bool>> RemoveNetworkAsync(Guid id, CancellationToken cancellationToken)
    {
        if (await db.AllowedNetworks.FirstOrDefaultAsync(n => n.Id == id, cancellationToken) is not { } entity)
        {
            return IntegrationsError.NotFound($"Allowed network {id} not found.");
        }

        if (SelfChangeError(entity.ClientId) is { } selfError)
        {
            return selfError;
        }

        db.AllowedNetworks.Remove(entity);
        await db.SaveChangesAsync(cancellationToken);
        cache.Invalidate();
        Log.NetworkChanged(logger, entity.ClientId, entity.Network, "removed");
        return true;
    }

    private IntegrationsError? SelfChangeError(string clientId)
    {
        var user = httpContextAccessor.HttpContext?.User;
        var settings = securityOptions.CurrentValue;
        if (user is null || !ServicePrincipals.IsServicePrincipal(user, settings))
        {
            return null;
        }

        // A service principal without a recognizable client id can't prove it isn't changing itself.
        var callerClientId = ServicePrincipals.GetClientId(user, settings);
        return callerClientId is null
            || !AllowListRules.TryNormalizeClientId(callerClientId, out var caller, out _)
            || string.Equals(caller, clientId, StringComparison.Ordinal)
            ? IntegrationsError.Forbidden("An integration can't change its own network allow list.")
            : null;
    }

    /// <summary>Saves and drops the cache; false when a concurrent request inserted the same entry first.</summary>
    private async Task<bool> TrySaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            cache.Invalidate();
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            return false;
        }
    }

    private static IntegrationsError? ValidateDescription(string? description, int maxLength) =>
        description is not null && description.Trim().Length > maxLength
            ? IntegrationsError.Invalid("description", $"Description must be at most {maxLength} characters.")
            : null;

    private static AllowedOriginDto ToDto(AllowedOrigin o) => new(o.Id, o.Origin, o.Description, o.CreatedAt);

    private static AllowedNetworkDto ToDto(AllowedNetwork n) => new(n.Id, n.ClientId, n.Network, n.Description, n.CreatedAt);
}
