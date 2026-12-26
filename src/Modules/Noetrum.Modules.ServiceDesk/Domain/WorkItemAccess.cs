using System.Linq.Expressions;
using Noetrum.Authorization;

namespace Noetrum.Modules.ServiceDesk.Domain;

/// <summary>Who is acting: their person id, the groups they belong to (from the directory) and their permissions.</summary>
public sealed record Actor(Guid? PersonId, IReadOnlySet<Guid> GroupIds, EffectivePermissions Permissions)
{
    public static Actor Nobody { get; } = new(null, new HashSet<Guid>(), EffectivePermissions.None);
}

/// <summary>
/// Row-level security for work items: turns an actor's scopes for one permission into a predicate
/// that EF translates to SQL and that also runs in memory against a loaded item.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><c>Own</c>: the actor is the requester, the creator, or the person a service request is for.</item>
/// <item><c>Assigned</c>: the actor is the assignee.</item>
/// <item><c>Group</c>: the assignment group is one the actor belongs to.</item>
/// <item><c>All</c>: every item.</item>
/// </list>
/// An actor with no scopes, or with no person record and no <c>All</c> scope, matches nothing.
/// </remarks>
public static class WorkItemAccess
{
    public static Expression<Func<WorkItem, bool>> Filter(Actor actor, string permission)
    {
        ArgumentNullException.ThrowIfNull(actor);

        var scopes = actor.Permissions.ScopesFor(permission);
        if (scopes.Contains(PermissionScope.All))
        {
            return _ => true;
        }

        if (actor.PersonId is not { } me || scopes.Count == 0)
        {
            return _ => false;
        }

        var own = scopes.Contains(PermissionScope.Own);
        var assigned = scopes.Contains(PermissionScope.Assigned);
        var inGroup = scopes.Contains(PermissionScope.Group) && actor.GroupIds.Count > 0;

        // List<T>.Contains keeps EF (and C# 14 span overload resolution) on the translatable path.
        var groups = actor.GroupIds.ToList();

        return w =>
            (own && (w.RequesterId == me || w.CreatedById == me || w.RequestedForId == me)) ||
            (assigned && w.AssigneeId == me) ||
            (inGroup && w.AssignmentGroupId != null && groups.Contains(w.AssignmentGroupId.Value));
    }

    public static bool Allows(Actor actor, string permission, WorkItem item) => Filter(actor, permission).Compile()(item);

    /// <summary>
    /// Whether the actor may move an item from its current assignment to the proposed one.
    /// <paramref name="current"/> is <c>null</c> on create. Whether the assignee belongs to the group
    /// is a validation concern checked separately.
    /// </summary>
    /// <remarks>
    /// Without <c>All</c> scope on <c>workitems.assign</c>:
    /// <list type="bullet">
    /// <item>Routing: anyone with an assign scope who can update the item (or is creating it) may hand it to any group, unassigned. The receiving team picks the person.</item>
    /// <item>Otherwise a new group must be one the actor belongs to, the item must be in their assign scope, and they need <c>Group</c> scope or be taking the item themselves.</item>
    /// <item>Anyone with an assign scope may take an item they can already update, or hand back their own assignment.</item>
    /// <item>Assigning someone else needs <c>Group</c> scope and membership of the resulting group.</item>
    /// </list>
    /// </remarks>
    /// <summary>
    /// Whether some assignment change to the item could be allowed by <see cref="CanAssign"/>: any change with an
    /// All scope, otherwise at least taking or routing an item the actor may assign or work on. Which change is
    /// allowed is still decided by <see cref="CanAssign"/> when it is made.
    /// </summary>
    public static bool MayChangeAssignment(Actor actor, WorkItem item)
    {
        ArgumentNullException.ThrowIfNull(actor);

        var scopes = actor.Permissions.ScopesFor(CorePermissions.WorkItemsAssign);
        if (scopes.Contains(PermissionScope.All))
        {
            return true;
        }

        return scopes.Count > 0 && actor.PersonId is not null
            && (Allows(actor, CorePermissions.WorkItemsAssign, item) || Allows(actor, CorePermissions.WorkItemsUpdate, item));
    }

    public static bool CanAssign(Actor actor, WorkItem? current, Guid? newGroup, Guid? newAssignee)
    {
        ArgumentNullException.ThrowIfNull(actor);

        var scopes = actor.Permissions.ScopesFor(CorePermissions.WorkItemsAssign);
        if (scopes.Contains(PermissionScope.All))
        {
            return true;
        }

        if (scopes.Count == 0 || actor.PersonId is not { } me)
        {
            return false;
        }

        var inAssignScope = current is null || Allows(actor, CorePermissions.WorkItemsAssign, current);
        var groupScope = scopes.Contains(PermissionScope.Group);
        var memberOfResultingGroup = newGroup is { } g && actor.GroupIds.Contains(g);
        var takingIt = newAssignee == me;

        if (newGroup != current?.AssignmentGroupId)
        {
            var canWorkOnIt = current is null || inAssignScope || Allows(actor, CorePermissions.WorkItemsUpdate, current);
            if (newGroup is not null && newAssignee is null && canWorkOnIt)
            {
                return true;
            }

            if (!(inAssignScope && memberOfResultingGroup && (groupScope || takingIt)))
            {
                return false;
            }
        }

        if (newAssignee == current?.AssigneeId)
        {
            return true;
        }

        if (takingIt)
        {
            return current is null || inAssignScope || Allows(actor, CorePermissions.WorkItemsUpdate, current);
        }

        if (newAssignee is null && current?.AssigneeId == me)
        {
            return true;
        }

        return inAssignScope && groupScope && memberOfResultingGroup;
    }
}
