using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Authorization;
using Noetrum.Modules.Integrations.Data;
using Noetrum.Modules.Integrations.Domain;
using Noetrum.Modules.Integrations.Web;
using Noetrum.SharedKernel.Domain;
using Npgsql;

namespace Noetrum.Modules.Integrations.Application;

/// <summary>
/// Enrols device agents. A fleet is one integration client. Its enrolment key is rolled out to every device, so it must be expected to
/// leak: it can enrol devices that aren't enrolled yet, and nothing else. In return the device gets a key that reports only itself.
/// </summary>
public sealed class AgentService(
    IntegrationsDbContext db,
    ICurrentCaller currentCaller,
    IHttpContextAccessor httpContextAccessor,
    IOptionsMonitor<SecurityOptions> securityOptions,
    IOptionsMonitor<IntegrationsOptions> options,
    TimeProvider timeProvider,
    ILogger<AgentService> logger)
{
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 200;

    public async Task<IntegrationsResult<AgentKeyDto>> EnrolAsync(EnrolAgentRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var caller = await currentCaller.GetAsync(cancellationToken);
        if (!caller.IsServicePrincipal || caller.ClientId is not { } clientId)
        {
            return IntegrationsError.Forbidden("Only integrations enrol devices: call with an enrolment key.");
        }

        // A key that can also report devices could speak for the whole fleet, and this one ends up on every device.
        if (caller.Permissions.Permissions.Any(p => p != CorePermissions.AgentsEnrol))
        {
            Log.EnrolmentKeyTooBroad(logger, clientId);
            return IntegrationsError.Forbidden($"An enrolment key may hold only {CorePermissions.AgentsEnrol}. Issue one that is limited to it.");
        }

        if (!IsValidExternalId(request.ExternalId))
        {
            return IntegrationsError.Invalid("externalId", $"External ids are 1-{EnrolledAgent.ExternalIdMaxLength} characters, without slashes, control characters or surrounding spaces.");
        }

        var externalId = request.ExternalId!;
        var name = request.Name?.Trim() ?? string.Empty;
        if (name.Length is 0 or > EnrolledAgent.NameMaxLength || name.Any(char.IsControl))
        {
            return IntegrationsError.Invalid("name", $"Name is required: at most {EnrolledAgent.NameMaxLength} characters, without control characters.");
        }

        if (await db.Clients.AsNoTracking().Where(c => c.ClientId == clientId).Select(c => (Guid?)c.Id).SingleOrDefaultAsync(cancellationToken) is not { } fleet)
        {
            return IntegrationsError.NotFound($"Integration client '{clientId}' is not registered.");
        }

        var settings = options.CurrentValue.Agents;
        var now = timeProvider.GetUtcNow();
        var agent = await db.Agents.SingleOrDefaultAsync(a => a.IntegrationClientId == fleet && a.ExternalId == externalId, cancellationToken);
        if (agent is null)
        {
            // Not exact when devices enrol at the same moment, which is fine: it stops a leaked key from filling the database.
            if (await db.Agents.CountAsync(a => a.IntegrationClientId == fleet, cancellationToken) >= settings.MaxPerClient)
            {
                Log.TooManyAgents(logger, clientId, settings.MaxPerClient);
                return IntegrationsError.Conflict("This fleet has as many devices as it may have. An Integration Admin can release some.");
            }

            agent = new EnrolledAgent(OrderedIds.Next(now), fleet, externalId, name, now);
            db.Agents.Add(agent);
        }
        else if (agent.MayEnrol(now))
        {
            agent.EnrolAgain(name, now);
        }
        else
        {
            Log.EnrolmentRefused(logger, externalId, clientId, agent.BlockedAt is null ? "it has a working key" : "it is blocked");
            return AlreadyEnrolled();
        }

        var issued = OfferKey(agent, now + settings.KeyLifetime);
        if (await SaveAsync(clientId, cancellationToken) is { } error)
        {
            return error;
        }

        Log.AgentEnrolled(logger, externalId, clientId, agent.NextKeyPrefix!, issued.ExpiresAt);
        return issued;
    }

    /// <summary>Gives the calling agent its next key. The one it called with works until the new one is used.</summary>
    public async Task<IntegrationsResult<AgentKeyDto>> RenewAsync(CancellationToken cancellationToken)
    {
        var caller = await currentCaller.GetAsync(cancellationToken);
        var prefix = httpContextAccessor.HttpContext?.User.FindFirst(ApiKeyAuthentication.KeyPrefixClaimType)?.Value;
        if (caller.AgentDevice is null || caller.ClientId is not { } clientId || prefix is null)
        {
            return IntegrationsError.Forbidden("Only an enrolled agent can renew its key, by calling with it.");
        }

        if (await db.Agents.SingleOrDefaultAsync(a => a.KeyPrefix == prefix, cancellationToken) is not { } agent)
        {
            return IntegrationsError.Conflict("This key was replaced or withdrawn in the meantime.");
        }

        var issued = OfferKey(agent, timeProvider.GetUtcNow() + options.CurrentValue.Agents.KeyLifetime);
        if (await SaveAsync(clientId, cancellationToken) is { } error)
        {
            return error;
        }

        Log.AgentKeyRenewed(logger, agent.ExternalId, clientId, agent.NextKeyPrefix!, issued.ExpiresAt);
        return issued;
    }

    /// <summary>A fleet's devices, the most recently added first.</summary>
    public async Task<IntegrationsResult<EnrolledAgentPage>> ListAsync(string clientId, string? search, Guid? after, int? limit, CancellationToken cancellationToken)
    {
        var take = limit ?? DefaultPageSize;
        if (take is < 1 or > MaxPageSize)
        {
            return IntegrationsError.Invalid("limit", $"Limit must be between 1 and {MaxPageSize}.");
        }

        if (await FindClientAsync(clientId, cancellationToken) is not { } client)
        {
            return IntegrationsError.NotFound($"Integration client '{clientId}' is not registered.");
        }

        var agents = db.Agents.AsNoTracking().Where(a => a.IntegrationClientId == client.Id);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = $"%{EscapeLike(search.Trim())}%";
            agents = agents.Where(a => EF.Functions.ILike(a.Name, pattern, "\\") || EF.Functions.ILike(a.ExternalId, pattern, "\\"));
        }

        if (after is { } cursor)
        {
            agents = agents.Where(a => a.Id < cursor);
        }

        var now = timeProvider.GetUtcNow();
        var page = await agents.OrderByDescending(a => a.Id).Take(take + 1)
            .Select(a => new EnrolledAgentDto(
                a.Id,
                a.ExternalId,
                a.Name,
                a.BlockedAt != null ? AgentStatus.Blocked
                    : a.KeyExpiresAt > now ? AgentStatus.Active
                    : a.NextKeyExpiresAt > now ? AgentStatus.Pending
                    : AgentStatus.Expired,
                a.EnrolledAt,
                a.KeyExpiresAt))
            .ToListAsync(cancellationToken);
        return new EnrolledAgentPage([.. page.Take(take)], page.Count > take ? page[take - 1].Id : null);
    }

    /// <summary>Stops a device's key at once and keeps the device from enrolling again, for one that was lost or is misbehaving.</summary>
    public Task<IntegrationsResult<bool>> BlockAsync(string clientId, Guid id, CancellationToken cancellationToken) =>
        ChangeAsync(clientId, id, "blocked", agent => agent.Block(timeProvider.GetUtcNow()), cancellationToken);

    /// <summary>Forgets a device: its key stops at once, and it may enrol again, for example after it was reinstalled.</summary>
    public Task<IntegrationsResult<bool>> ReleaseAsync(string clientId, Guid id, CancellationToken cancellationToken) =>
        ChangeAsync(clientId, id, "released", agent => db.Agents.Remove(agent), cancellationToken);

    /// <summary>As the CMDB checks them: an id accepted here must be one the device can report with.</summary>
    internal static bool IsValidExternalId(string? externalId) =>
        externalId is { Length: > 0 and <= EnrolledAgent.ExternalIdMaxLength }
        && externalId.Trim().Length == externalId.Length
        && !externalId.Any(c => char.IsControl(c) || c is '/' or '\\');

    private static AgentKeyDto OfferKey(EnrolledAgent agent, DateTimeOffset expiresAt)
    {
        var (key, prefix, hash) = ApiKeySecrets.Generate(ApiKeySecrets.AgentMarker);
        agent.OfferKey(prefix, hash, expiresAt);
        return new AgentKeyDto(agent.ExternalId, key, expiresAt);
    }

    private async Task<IntegrationsResult<bool>> ChangeAsync(string clientId, Guid id, string change, Action<EnrolledAgent> apply, CancellationToken cancellationToken)
    {
        if (await FindClientAsync(clientId, cancellationToken) is not { } client
            || await db.Agents.SingleOrDefaultAsync(a => a.Id == id && a.IntegrationClientId == client.Id, cancellationToken) is not { } agent)
        {
            return IntegrationsError.NotFound($"Agent {id} not found for '{clientId}'.");
        }

        if (IntegrationCallers.IsSelfOrUnidentified(httpContextAccessor.HttpContext?.User, securityOptions.CurrentValue, client.ClientId))
        {
            return IntegrationsError.Forbidden("An integration can't change its own agents.");
        }

        apply(agent);
        if (await SaveAsync(client.ClientId, cancellationToken) is { } error)
        {
            return error;
        }

        Log.AgentChanged(logger, agent.ExternalId, client.ClientId, change);
        return true;
    }

    private async Task<IntegrationClient?> FindClientAsync(string clientId, CancellationToken cancellationToken) =>
        AllowListRules.TryNormalizeClientId(clientId, out var normalized, out _)
            ? await db.Clients.AsNoTracking().SingleOrDefaultAsync(c => c.ClientId == normalized, cancellationToken)
            : null;

    private async Task<IntegrationsError?> SaveAsync(string clientId, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two calls for the same device, or a key's first use while it was being replaced.
            db.ChangeTracker.Clear();
            Log.AgentConflict(logger, clientId);
            return IntegrationsError.Conflict("The device's enrolment changed at the same moment. Try again.");
        }
    }

    private static IntegrationsError AlreadyEnrolled() =>
        IntegrationsError.Conflict("This device can't enrol: it already has, or it was blocked. An Integration Admin can release it.");

    private static string EscapeLike(string text) =>
        text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);
}
