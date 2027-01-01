using System.Linq.Expressions;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Noetrum.Authorization;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.ServiceDesk.Domain;

namespace Noetrum.Modules.ServiceDesk.Application;

[JsonConverter(typeof(JsonStringEnumConverter<ReportAudience>))]
public enum ReportAudience
{
    /// <summary>Only the person who made it.</summary>
    Private,

    /// <summary>Everyone who can see reports.</summary>
    Everyone,

    /// <summary>People with at least one of the roles, who can also see reports.</summary>
    Roles,
}

/// <param name="Roles">Keys of the roles it's shared with; only for <c>Roles</c>.</param>
public sealed record ReportSharingDto(ReportAudience Audience, IReadOnlyList<string> Roles)
{
    internal static ReportSharingDto Of(IShareable item) =>
        new(!item.IsShared ? ReportAudience.Private : item.Roles.Count == 0 ? ReportAudience.Everyone : ReportAudience.Roles, item.Roles);
}

/// <summary>
/// Who sees and changes saved reports and dashboards: people their own, and shared ones as far as they're shared. Holders
/// of <c>reports.share</c> look after everything that's shared. Sharing gives nobody access to tickets.
/// </summary>
public sealed class ReportSharing(ICurrentCaller currentCaller, ICurrentPerson currentPerson, IRoleNames roleNames)
{
    public sealed record Viewer(Guid? PersonId, IReadOnlyList<string> RoleKeys, bool CanShare)
    {
        public bool CanSee(IShareable item) =>
            IsOwner(item) || (item.IsShared && (CanShare || item.Roles.Count == 0 || item.Roles.Any(RoleKeys.Contains)));

        public bool CanEdit(IShareable item) => item.IsShared ? CanShare : IsOwner(item);

        private bool IsOwner(IShareable item) => PersonId is { } me && item.OwnerId == me;
    }

    public async Task<Viewer> GetViewerAsync(CancellationToken cancellationToken)
    {
        var permissions = (await currentCaller.GetAsync(cancellationToken)).Permissions;
        var person = await currentPerson.GetAsync(cancellationToken);
        return new Viewer(person is { Kind: PersonKind.Person } ? person.Id : null, permissions.RoleKeys, permissions.Has(CorePermissions.ReportsShare));
    }

    /// <summary>What the viewer can see. The roles are compared here: there are few shared items, as their number is limited.</summary>
    public static async Task<List<T>> ListVisibleAsync<T>(IQueryable<T> items, Viewer viewer, CancellationToken cancellationToken) where T : class, IShareable
    {
        ArgumentNullException.ThrowIfNull(viewer);
        Expression<Func<T, bool>> reachable = viewer.PersonId is { } me ? i => i.OwnerId == me || i.IsShared : i => i.IsShared;
        return [.. (await items.AsNoTracking().Where(reachable).ToListAsync(cancellationToken)).Where(viewer.CanSee)];
    }

    /// <summary>Checks who to share with, and gives what to store.</summary>
    /// <param name="current">What it's replacing, whose roles may have been deleted since: they match nobody, and don't block other edits.</param>
    public async Task<(bool IsShared, IReadOnlyList<string> Roles, WorkItemError? Error)> ReadAsync(
        ReportSharingDto? sharing, Viewer viewer, IShareable? current, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        if (sharing is null or { Audience: ReportAudience.Private })
        {
            return (false, [], null);
        }

        if (!Enum.IsDefined(sharing.Audience))
        {
            return (false, [], WorkItemError.Invalid("sharing", "Share with nobody, everyone or roles."));
        }

        if (!viewer.CanShare)
        {
            return (false, [], WorkItemError.Forbidden("Sharing reports and dashboards requires reports.share."));
        }

        if (sharing.Audience == ReportAudience.Everyone)
        {
            return (true, [], null);
        }

        // No roles would mean everyone once stored.
        var roles = (sharing.Roles ?? []).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        if (roles.Count is 0 or > SavedReport.MaxRoles)
        {
            return (false, [], WorkItemError.Invalid("sharing.roles", $"Choose 1 to {SavedReport.MaxRoles} roles."));
        }

        var known = (await roleNames.ListAsync(cancellationToken)).Select(r => r.Key).Concat(current?.Roles ?? []).ToHashSet(StringComparer.Ordinal);
        var unknown = roles.Where(r => r is null || !known.Contains(r)).ToList();
        return unknown.Count > 0
            ? (false, [], WorkItemError.Invalid("sharing.roles", $"There's no role {string.Join(", ", unknown.Select(r => $"'{r}'"))}."))
            : (true, roles, null);
    }

    public async Task<IReadOnlyList<RoleName>> ListRolesAsync(CancellationToken cancellationToken) => await roleNames.ListAsync(cancellationToken);
}
