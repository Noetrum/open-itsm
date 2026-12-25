using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Authorization;
using Noetrum.Modules.Integrations.Data;
using Noetrum.Modules.Integrations.Domain;
using Noetrum.SharedKernel.Concurrency;
using Npgsql;

namespace Noetrum.Modules.Integrations.Application;

/// <summary>
/// Registers integration clients and their API keys. Duties are split so no one role can give an
/// integration broad access on its own:
/// <list type="bullet">
/// <item>Integration Admins (<c>integrations.manage</c>) create, disable and delete clients, set rate limits and issue keys.</item>
/// <item>Granting a client permissions is a role assignment: it needs <c>roles.assign</c>, plus
/// <c>roles.assign_privileged</c> when a privileged permission is added or removed.</item>
/// <item>Issuing a key for a client that holds a privileged permission also needs <c>roles.assign_privileged</c>,
/// since whoever holds the key can use it.</item>
/// <item>An integration can't change its own client or keys, so a leaked credential can't widen or renew itself.</item>
/// </list>
/// </summary>
public sealed class IntegrationClientService(
    IntegrationsDbContext db,
    AllowListCache allowListCache,
    PermissionCatalog catalog,
    ICurrentCaller currentCaller,
    IHttpContextAccessor httpContextAccessor,
    IOptionsMonitor<SecurityOptions> securityOptions,
    IOptionsMonitor<IntegrationsOptions> options,
    TimeProvider timeProvider,
    ILogger<IntegrationClientService> logger)
{
    public const int MaxActiveKeysPerClient = 10;
    public static readonly TimeSpan MaxKeyLifetime = TimeSpan.FromDays(365);

    public async Task<IReadOnlyList<IntegrationClientDto>> ListAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        return await db.Clients.AsNoTracking()
            .OrderBy(c => c.ClientId)
            .Select(c => new IntegrationClientDto(
                c.ClientId,
                c.Name,
                c.Description,
                c.IsEnabled,
                c.Permissions,
                c.RateLimitPerMinute,
                db.ApiKeys.Count(k => k.IntegrationClientId == c.Id && k.RevokedAt == null && k.ExpiresAt > now),
                c.CreatedAt,
                c.UpdatedAt))
            .ToListAsync(cancellationToken);
    }

    public async Task<Versioned<IntegrationClientDto>?> GetAsync(string clientId, CancellationToken cancellationToken)
    {
        if (!AllowListRules.TryNormalizeClientId(clientId, out var normalized, out _))
        {
            return null;
        }

        var client = await db.Clients.AsNoTracking().SingleOrDefaultAsync(c => c.ClientId == normalized, cancellationToken);
        return client is null ? null : new Versioned<IntegrationClientDto>(await ToDtoAsync(client, cancellationToken), client.Version);
    }

    public async Task<IntegrationsResult<Versioned<IntegrationClientDto>>> CreateAsync(CreateIntegrationClientRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!AllowListRules.TryNormalizeClientId(request.ClientId, out var clientId, out var clientError))
        {
            return IntegrationsError.Invalid("clientId", clientError);
        }

        if (ValidateDetails(request.Name, request.Description, request.RateLimitPerMinute) is { } invalid)
        {
            return invalid;
        }

        if (SelfChangeError(clientId) is { } selfError)
        {
            return selfError;
        }

        if (await db.Clients.AnyAsync(c => c.ClientId == clientId, cancellationToken))
        {
            return IntegrationsError.Conflict($"Integration client '{clientId}' is already registered.");
        }

        var now = timeProvider.GetUtcNow();
        var client = new IntegrationClient(Guid.CreateVersion7(now), clientId, (request.Name ?? string.Empty).Trim(), request.Description?.Trim() ?? string.Empty, now);
        client.Update(client.Name, client.Description, isEnabled: true, request.RateLimitPerMinute, now);
        db.Clients.Add(client);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            return IntegrationsError.Conflict($"Integration client '{clientId}' is already registered.");
        }

        Log.ClientChanged(logger, clientId, "registered");
        return new Versioned<IntegrationClientDto>(await ToDtoAsync(client, cancellationToken), client.Version);
    }

    public async Task<IntegrationsResult<Versioned<IntegrationClientDto>>> UpdateAsync(
        string clientId, UpdateIntegrationClientRequest request, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var (client, error) = await FindForWriteAsync(clientId, ifMatch, cancellationToken);
        if (error is not null || client is null)
        {
            return error ?? IntegrationsError.NotFound($"Integration client '{clientId}' is not registered.");
        }

        if (ValidateDetails(request.Name, request.Description, request.RateLimitPerMinute) is { } invalid)
        {
            return invalid;
        }

        var wasEnabled = client.IsEnabled;
        client.Update((request.Name ?? string.Empty).Trim(), request.Description?.Trim() ?? string.Empty, request.IsEnabled, request.RateLimitPerMinute, timeProvider.GetUtcNow());
        if (await SaveAsync(client.ClientId, cancellationToken) is { } saveError)
        {
            return saveError;
        }

        Log.ClientChanged(logger, client.ClientId, wasEnabled == client.IsEnabled ? "updated" : client.IsEnabled ? "enabled" : "disabled");
        return new Versioned<IntegrationClientDto>(await ToDtoAsync(client, cancellationToken), client.Version);
    }

    /// <summary>Deletes a client with its API keys and allowed networks. Its audit history is kept.</summary>
    public async Task<IntegrationsResult<bool>> DeleteAsync(string clientId, string? ifMatch, CancellationToken cancellationToken)
    {
        var (client, error) = await FindForWriteAsync(clientId, ifMatch, cancellationToken);
        if (error is not null || client is null)
        {
            return error ?? IntegrationsError.NotFound($"Integration client '{clientId}' is not registered.");
        }

        db.Clients.Remove(client);
        db.ApiKeys.RemoveRange(await db.ApiKeys.Where(k => k.IntegrationClientId == client.Id).ToListAsync(cancellationToken));
        db.AllowedNetworks.RemoveRange(await db.AllowedNetworks.Where(n => n.ClientId == client.ClientId).ToListAsync(cancellationToken));
        if (await SaveAsync(client.ClientId, cancellationToken) is { } saveError)
        {
            return saveError;
        }

        allowListCache.Invalidate();
        Log.ClientChanged(logger, client.ClientId, "deleted");
        return true;
    }

    public async Task<Versioned<ClientPermissionsDto>?> GetPermissionsAsync(string clientId, CancellationToken cancellationToken) =>
        await GetAsync(clientId, cancellationToken) is { } found
            ? new Versioned<ClientPermissionsDto>(new(found.Value.ClientId, found.Value.Name, found.Value.IsEnabled, found.Value.Permissions), found.Version)
            : null;

    public async Task<IntegrationsResult<Versioned<ClientPermissionsDto>>> SetPermissionsAsync(
        string clientId, SetClientPermissionsRequest request, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var (client, error) = await FindForWriteAsync(clientId, ifMatch, cancellationToken);
        if (error is not null || client is null)
        {
            return error ?? IntegrationsError.NotFound($"Integration client '{clientId}' is not registered.");
        }

        var requested = (request.Permissions ?? []).Select(p => p?.Trim() ?? string.Empty).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        if (requested.Count > IntegrationClient.MaxPermissions)
        {
            return IntegrationsError.Invalid("permissions", $"A client can hold at most {IntegrationClient.MaxPermissions} permissions.");
        }

        if (requested.FirstOrDefault(p => !catalog.TryGet(p, out _)) is { } unknown)
        {
            return IntegrationsError.Invalid("permissions", $"'{unknown}' is not a permission. See GET /api/v1/permissions.");
        }

        // Removing a privileged permission is as sensitive as adding one (it can lock out break-glass automation).
        var changed = requested.Except(client.Permissions, StringComparer.Ordinal).Concat(client.Permissions.Except(requested, StringComparer.Ordinal));
        var privileged = changed.Where(IsPrivileged).ToList();
        var caller = await currentCaller.GetAsync(cancellationToken);
        if (privileged.Count > 0 && !caller.Permissions.Has(CorePermissions.RolesAssignPrivileged))
        {
            Log.ClientPermissionsDenied(logger, client.ClientId, string.Join(", ", privileged));
            return IntegrationsError.Forbidden($"Changing privileged permissions ({string.Join(", ", privileged)}) needs {CorePermissions.RolesAssignPrivileged}.");
        }

        client.SetPermissions(requested, timeProvider.GetUtcNow());
        if (await SaveAsync(client.ClientId, cancellationToken) is { } saveError)
        {
            return saveError;
        }

        Log.ClientPermissionsChanged(logger, client.ClientId, requested.Count, privileged.Count > 0);
        return new Versioned<ClientPermissionsDto>(new(client.ClientId, client.Name, client.IsEnabled, client.Permissions), client.Version);
    }

    public async Task<IntegrationsResult<IReadOnlyList<ApiKeyDto>>> ListKeysAsync(string clientId, CancellationToken cancellationToken)
    {
        if (await FindAsync(clientId, cancellationToken) is not { } client)
        {
            return IntegrationsError.NotFound($"Integration client '{clientId}' is not registered.");
        }

        var now = timeProvider.GetUtcNow();
        var keys = await db.ApiKeys.AsNoTracking()
            .Where(k => k.IntegrationClientId == client.Id)
            .OrderByDescending(k => k.CreatedAt)
            .ToListAsync(cancellationToken);
        return keys.Select(k => ToDto(k, now)).ToList();
    }

    public async Task<IntegrationsResult<CreatedApiKeyDto>> CreateKeyAsync(string clientId, CreateApiKeyRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (await FindAsync(clientId, cancellationToken) is not { } client)
        {
            return IntegrationsError.NotFound($"Integration client '{clientId}' is not registered.");
        }

        if (SelfChangeError(client.ClientId) is { } selfError)
        {
            return selfError;
        }

        var name = request.Name?.Trim() ?? string.Empty;
        if (name.Length is 0 or > ApiKey.NameMaxLength)
        {
            return IntegrationsError.Invalid("name", $"Name is required: at most {ApiKey.NameMaxLength} characters.");
        }

        var now = timeProvider.GetUtcNow();
        if (request.ExpiresAt is not { } expiresAt || expiresAt <= now || expiresAt > now + MaxKeyLifetime)
        {
            return IntegrationsError.Invalid("expiresAt", $"Keys must expire: give an expiry in the future, at most {MaxKeyLifetime.TotalDays:0} days ahead.");
        }

        var permissions = (request.Permissions ?? []).Select(p => p?.Trim() ?? string.Empty).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        if (permissions.FirstOrDefault(p => !client.Permissions.Contains(p, StringComparer.Ordinal)) is { } notHeld)
        {
            return IntegrationsError.Invalid("permissions", $"'{notHeld}' isn't one of the client's permissions; a key can only narrow them.");
        }

        var effective = permissions.Count > 0 ? permissions : client.Permissions;
        var caller = await currentCaller.GetAsync(cancellationToken);
        if (effective.Any(IsPrivileged) && !caller.Permissions.Has(CorePermissions.RolesAssignPrivileged))
        {
            Log.ApiKeyDenied(logger, client.ClientId);
            return IntegrationsError.Forbidden($"This key would carry privileged permissions; issuing it needs {CorePermissions.RolesAssignPrivileged}.");
        }

        var active = await db.ApiKeys.CountAsync(k => k.IntegrationClientId == client.Id && k.RevokedAt == null && k.ExpiresAt > now, cancellationToken);
        if (active >= MaxActiveKeysPerClient)
        {
            return IntegrationsError.Invalid("name", $"A client can have at most {MaxActiveKeysPerClient} active keys. Revoke one first.");
        }

        var (secret, prefix, hash) = ApiKeySecrets.Generate();
        var key = new ApiKey(Guid.CreateVersion7(now), client.Id, name, prefix, hash, now, expiresAt) { Permissions = permissions };
        db.ApiKeys.Add(key);
        await db.SaveChangesAsync(cancellationToken);

        Log.ApiKeyIssued(logger, client.ClientId, prefix, expiresAt);
        return new CreatedApiKeyDto(ToDto(key, now), secret);
    }

    public async Task<IntegrationsResult<bool>> RevokeKeyAsync(string clientId, Guid keyId, CancellationToken cancellationToken)
    {
        if (await FindAsync(clientId, cancellationToken) is not { } client)
        {
            return IntegrationsError.NotFound($"Integration client '{clientId}' is not registered.");
        }

        if (await db.ApiKeys.SingleOrDefaultAsync(k => k.Id == keyId && k.IntegrationClientId == client.Id, cancellationToken) is not { } key)
        {
            return IntegrationsError.NotFound($"API key {keyId} not found for '{client.ClientId}'.");
        }

        // A leaked key may revoke itself (or a sibling): that only ever reduces access.
        key.Revoke(timeProvider.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        Log.ApiKeyRevoked(logger, client.ClientId, key.Prefix);
        return true;
    }

    private bool IsPrivileged(string permission) => !catalog.TryGet(permission, out var definition) || definition.IsPrivileged;

    private async Task<IntegrationClient?> FindAsync(string clientId, CancellationToken cancellationToken) =>
        AllowListRules.TryNormalizeClientId(clientId, out var normalized, out _)
            ? await db.Clients.AsNoTracking().SingleOrDefaultAsync(c => c.ClientId == normalized, cancellationToken)
            : null;

    private async Task<(IntegrationClient? Client, IntegrationsError? Error)> FindForWriteAsync(string clientId, string? ifMatch, CancellationToken cancellationToken)
    {
        if (!AllowListRules.TryNormalizeClientId(clientId, out var normalized, out _)
            || await db.Clients.SingleOrDefaultAsync(c => c.ClientId == normalized, cancellationToken) is not { } client)
        {
            return (null, IntegrationsError.NotFound($"Integration client '{clientId}' is not registered."));
        }

        if (SelfChangeError(client.ClientId) is { } selfError)
        {
            return (null, selfError);
        }

        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return (null, IntegrationsError.PreconditionRequired);
        }

        if (!EntityTag.TryParse(ifMatch, out var expected) || expected != client.Version)
        {
            Log.ClientConflict(logger, client.ClientId);
            return (null, IntegrationsError.PreconditionFailed);
        }

        // Loaded at the If-Match version, so the UPDATE/DELETE's "WHERE xmin = ..." catches a concurrent write.
        return (client, null);
    }

    private async Task<IntegrationsError?> SaveAsync(string clientId, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateConcurrencyException)
        {
            Log.ClientConflict(logger, clientId);
            return IntegrationsError.PreconditionFailed;
        }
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
            ? IntegrationsError.Forbidden("An integration can't change its own client or API keys.")
            : null;
    }

    private IntegrationsError? ValidateDetails(string? name, string? description, int? rateLimitPerMinute)
    {
        if (name is null || name.Trim().Length is 0 or > IntegrationClient.NameMaxLength)
        {
            return IntegrationsError.Invalid("name", $"Name is required: at most {IntegrationClient.NameMaxLength} characters.");
        }

        if (description is not null && description.Trim().Length > IntegrationClient.DescriptionMaxLength)
        {
            return IntegrationsError.Invalid("description", $"Description must be at most {IntegrationClient.DescriptionMaxLength} characters.");
        }

        return rateLimitPerMinute is < 1 or > RateLimitOptions.MaxPerMinute
            ? IntegrationsError.Invalid("rateLimitPerMinute", $"Rate limit must be 1-{RateLimitOptions.MaxPerMinute} requests per minute (the default is {options.CurrentValue.RateLimits.ClientPerMinute}).")
            : null;
    }

    private async Task<IntegrationClientDto> ToDtoAsync(IntegrationClient c, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var activeKeys = await db.ApiKeys.CountAsync(k => k.IntegrationClientId == c.Id && k.RevokedAt == null && k.ExpiresAt > now, cancellationToken);
        return new IntegrationClientDto(c.ClientId, c.Name, c.Description, c.IsEnabled, c.Permissions, c.RateLimitPerMinute, activeKeys, c.CreatedAt, c.UpdatedAt);
    }

    private static ApiKeyDto ToDto(ApiKey k, DateTimeOffset now) => new(
        k.Id,
        k.Name,
        k.Prefix,
        k.Permissions,
        k.RevokedAt is not null ? ApiKeyStatus.Revoked : k.ExpiresAt <= now ? ApiKeyStatus.Expired : ApiKeyStatus.Active,
        k.CreatedAt,
        k.ExpiresAt,
        k.RevokedAt);
}
