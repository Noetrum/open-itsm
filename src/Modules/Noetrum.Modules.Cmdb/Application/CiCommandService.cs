using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Modules.Cmdb.Data;
using Noetrum.Modules.Cmdb.Domain;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.People.Contracts;
using Noetrum.SharedKernel.Concurrency;
using Noetrum.SharedKernel.Domain;
using Npgsql;

namespace Noetrum.Modules.Cmdb.Application;

/// <summary>
/// Defines commands for configuration items: Configuration Admins (<c>metadata.manage</c>) manage them, and whoever can
/// change items lists the active ones their roles include. <see cref="CmdbService"/> runs them.
/// </summary>
public sealed partial class CiCommandService(
    CmdbDbContext db, ITypeCatalog catalog, IDirectory directory, IRoleNames roleNames, ICurrentCaller currentCaller, TimeProvider timeProvider, ILogger<CiCommandService> logger)
{
    public async Task<IReadOnlyList<CiCommandDto>> ListAsync(CancellationToken cancellationToken) =>
        [.. (await db.Commands.AsNoTracking().OrderBy(c => c.TypeKey).ThenBy(c => c.Order).ThenBy(c => c.Name).ToListAsync(cancellationToken)).Select(ToDto)];

    /// <summary>The active commands the caller's roles include; with a type, those offered on its items, in order.</summary>
    public async Task<CmdbResult<IReadOnlyList<CiCommandDto>>> ListMineAsync(string? typeKey, CancellationToken cancellationToken)
    {
        var active = db.Commands.AsNoTracking().Where(c => c.IsActive);
        if (typeKey is not null)
        {
            if ((await FindTypeAsync(typeKey, cancellationToken))?.Lineage.ToList() is not { } lineage)
            {
                return CmdbError.Invalid("type", $"There's no configuration item type '{typeKey}'.");
            }

            active = active.Where(c => lineage.Contains(c.TypeKey)).OrderBy(c => c.Order).ThenBy(c => c.Name);
        }
        else
        {
            active = active.OrderBy(c => c.TypeKey).ThenBy(c => c.Order).ThenBy(c => c.Name);
        }

        var commands = await active.ToListAsync(cancellationToken);
        var roles = (await currentCaller.GetAsync(cancellationToken)).Permissions.RoleKeys;
        return commands.Where(c => c.IsFor(roles)).Select(ToDto).ToList();
    }

    public async Task<VersionedCiCommand?> GetAsync(string key, CancellationToken cancellationToken) =>
        await db.Commands.AsNoTracking().SingleOrDefaultAsync(c => c.Key == key, cancellationToken) is { } command ? ToVersioned(command) : null;

    public async Task<CmdbResult<VersionedCiCommand>> CreateAsync(CreateCiCommandRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var errors = await ValidateAsync(request.TypeKey, request.Name, request.Patch, request.Order, request.Roles, currentRoles: [], cancellationToken);
        if (request.Key is null || !KeyPattern().IsMatch(request.Key))
        {
            errors["key"] = ["Use 2 to 63 lowercase letters, digits and underscores, starting with a letter."];
        }

        if (errors.Count > 0)
        {
            return CmdbError.Invalid(errors);
        }

        // Concurrent creates could pass this check together and overshoot by a few; the cap only bounds what's listed.
        if (await db.Commands.CountAsync(cancellationToken) >= CiCommand.MaxCount)
        {
            return CmdbError.Conflict($"There can be at most {CiCommand.MaxCount} commands for configuration items. Delete one first.");
        }

        var now = timeProvider.GetUtcNow();
        var command = new CiCommand(OrderedIds.Next(now), request.Key!, request.TypeKey, request.Name.Trim(), request.Patch.DeepClone().AsObject(), request.Order, now) { IsActive = request.IsActive };
        command.SetRoles(request.Roles ?? []);
        db.Commands.Add(command);
        if (await SaveAsync(command.Key, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogCreated(logger, command.Key, command.TypeKey);
        return ToVersioned(command);
    }

    public async Task<CmdbResult<VersionedCiCommand>> UpdateAsync(string key, UpdateCiCommandRequest request, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var found = await FindForWriteAsync(key, ifMatch, cancellationToken);
        if (found.Value is not { } command)
        {
            return found.Error!;
        }

        var errors = await ValidateAsync(request.TypeKey, request.Name, request.Patch, request.Order, request.Roles, command.Roles, cancellationToken);
        if (errors.Count > 0)
        {
            return CmdbError.Invalid(errors);
        }

        command.Replace(request.TypeKey, request.Name.Trim(), request.Patch.DeepClone().AsObject(), request.Order, request.IsActive, timeProvider.GetUtcNow());
        if (request.Roles is { } roles)
        {
            command.SetRoles(roles);
        }

        if (await SaveAsync(key, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogUpdated(logger, key, command.TypeKey, command.IsActive);
        return ToVersioned(command);
    }

    public async Task<CmdbError?> DeleteAsync(string key, string? ifMatch, CancellationToken cancellationToken)
    {
        var found = await FindForWriteAsync(key, ifMatch, cancellationToken);
        if (found.Value is not { } command)
        {
            return found.Error;
        }

        db.Commands.Remove(command);
        if (await SaveAsync(key, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        LogDeleted(logger, key);
        return null;
    }

    private async Task<CmdbResult<CiCommand>> FindForWriteAsync(string key, string? ifMatch, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return CmdbError.PreconditionRequired;
        }

        if (await db.Commands.SingleOrDefaultAsync(c => c.Key == key, cancellationToken) is not { } command)
        {
            return CmdbError.Of(CmdbErrorKind.NotFound, $"Command '{key}' does not exist.");
        }

        return EntityTag.TryParse(ifMatch, out var expected) && expected == command.Version ? command : CmdbError.PreconditionFailed;
    }

    private async Task<CmdbError?> SaveAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateConcurrencyException)
        {
            return CmdbError.PreconditionFailed;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            return CmdbError.Conflict($"A command with key '{key}' already exists.");
        }
    }

    private async Task<TypeSchemaInfo?> FindTypeAsync(string? typeKey, CancellationToken cancellationToken) =>
        (await catalog.ListTypesAsync(cancellationToken)).FirstOrDefault(t => t.Key == typeKey && t.Family == BaseFamily.ConfigurationItem);

    /// <param name="currentRoles">Roles the command already has, which may since have been deleted: they match nobody, and don't block other edits.</param>
    private async Task<Dictionary<string, List<string>>> ValidateAsync(
        string? typeKey, string? name, JsonObject? patch, int order, IReadOnlyList<string>? roles, IReadOnlyList<string> currentRoles, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > CiCommand.NameMaxLength || name.Any(char.IsControl))
        {
            errors["name"] = [$"A name of at most {CiCommand.NameMaxLength} characters, without control characters, is required."];
        }

        if (order is < 0 or > CiCommand.MaxOrder)
        {
            errors["order"] = [$"Order must be between 0 and {CiCommand.MaxOrder}."];
        }

        if (await FindTypeAsync(typeKey, cancellationToken) is null)
        {
            errors["typeKey"] = ["Choose a configuration item type (GET /api/v1/types). Commands apply to it and the types derived from it."];
        }

        if (await CheckPatchAsync(patch, cancellationToken) is { } problem)
        {
            errors["patch"] = [problem];
        }

        if (roles is { Count: > CiCommand.MaxRoles })
        {
            errors["roles"] = [$"Choose at most {CiCommand.MaxRoles} roles, or none for everyone who can change configuration items."];
        }
        else if (roles is { Count: > 0 })
        {
            var known = (await roleNames.ListAsync(cancellationToken)).Select(r => r.Key).Concat(currentRoles).ToHashSet(StringComparer.Ordinal);
            var unknown = roles.Where(r => r is null || !known.Contains(r)).ToList();
            if (unknown.Count > 0)
            {
                errors["roles"] = [$"There's no role {string.Join(", ", unknown.Select(r => $"'{r}'"))}."];
            }
        }

        return errors;
    }

    private async Task<string?> CheckPatchAsync(JsonObject? patch, CancellationToken cancellationToken)
    {
        if (patch is null || patch.Count == 0)
        {
            return "Set at least one field.";
        }

        if (patch.ToJsonString(CompactJson).Length > CiCommand.PatchMaxLength)
        {
            return $"The patch can be at most {CiCommand.PatchMaxLength} characters of JSON.";
        }

        var (read, error) = CiCommandPatch.Read(patch);
        return read?.OwnerGroupId is { } groupId && !(await directory.GetGroupsAsync([groupId], cancellationToken)).ContainsKey(groupId)
            ? "The group in 'ownerGroupId' doesn't exist."
            : error;
    }

    // Measures what an admin wrote, as the web app does: non-ASCII text isn't inflated to \uXXXX escapes. Only used for length.
    private static readonly JsonSerializerOptions CompactJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static VersionedCiCommand ToVersioned(CiCommand c) => new(ToDto(c), c.Version);

    private static CiCommandDto ToDto(CiCommand c) => new(c.Id, c.Key, c.TypeKey, c.Name, c.Patch.DeepClone().AsObject(), c.Order, c.IsActive, c.UpdatedAt, c.Roles);

    [GeneratedRegex("^[a-z][a-z0-9_]{1,62}$")]
    private static partial Regex KeyPattern();

    [LoggerMessage(EventId = 12052, Level = LogLevel.Information, Message = "Created configuration item command {Key} for {TypeKey}")]
    private static partial void LogCreated(ILogger logger, string key, string typeKey);

    [LoggerMessage(EventId = 12053, Level = LogLevel.Information, Message = "Updated configuration item command {Key} for {TypeKey} (active: {IsActive})")]
    private static partial void LogUpdated(ILogger logger, string key, string typeKey, bool isActive);

    [LoggerMessage(EventId = 12054, Level = LogLevel.Information, Message = "Deleted configuration item command {Key}")]
    private static partial void LogDeleted(ILogger logger, string key);
}
