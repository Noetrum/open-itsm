using System.Linq.Expressions;
using Noetrum.Authorization;

namespace Noetrum.Modules.ServiceDesk.Domain;

/// <summary>
/// Row-level security for work items: turns a caller's scopes for one permission into a predicate
/// that EF translates to SQL and that also runs in memory against a loaded item.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><c>Own</c>: the caller is the requester or the creator.</item>
/// <item><c>Assigned</c>: the caller is the assignee.</item>
/// <item><c>Group</c>: the assignment group is one of the caller's groups.</item>
/// <item><c>All</c>: every item.</item>
/// </list>
/// A caller with no scopes, or with no subject and no <c>All</c> scope, matches nothing.
/// </remarks>
public static class WorkItemAccess
{
    public static Expression<Func<WorkItem, bool>> Filter(Caller caller, string permission)
    {
        ArgumentNullException.ThrowIfNull(caller);

        var scopes = caller.Permissions.ScopesFor(permission);
        if (scopes.Contains(PermissionScope.All))
        {
            return _ => true;
        }

        var subject = caller.Subject;
        if (subject is null || scopes.Count == 0)
        {
            return _ => false;
        }

        var own = scopes.Contains(PermissionScope.Own);
        var assigned = scopes.Contains(PermissionScope.Assigned);
        var inGroup = scopes.Contains(PermissionScope.Group) && caller.Groups.Count > 0;
        var groups = caller.Groups.ToList();

        return w =>
            (own && (w.RequesterSubject == subject || w.CreatedBySubject == subject)) ||
            (assigned && w.AssigneeSubject == subject) ||
            (inGroup && w.AssignmentGroup != null && groups.Contains(w.AssignmentGroup));
    }

    public static bool Allows(Caller caller, string permission, WorkItem item) => Filter(caller, permission).Compile()(item);

    /// <summary>
    /// Whether the caller may move an item from its current assignment to the proposed one.
    /// <paramref name="current"/> is <c>null</c> on create.
    /// </summary>
    /// <remarks>
    /// Without <c>All</c> scope on <c>workitems.assign</c>:
    /// <list type="bullet">
    /// <item>A new group must be one the caller holds <c>Group</c> scope over, and the item must already be in their assign scope.</item>
    /// <item>Anyone with an assign scope may take an item they can already update, or hand back their own assignment.</item>
    /// <item>Assigning someone else needs <c>Group</c> scope over the resulting group.</item>
    /// </list>
    /// Group membership of the assignee isn't checked until the People module exists.
    /// </remarks>
    public static bool CanAssign(Caller caller, WorkItem? current, string? newGroup, string? newAssignee)
    {
        ArgumentNullException.ThrowIfNull(caller);

        var scopes = caller.Permissions.ScopesFor(CorePermissions.WorkItemsAssign);
        if (scopes.Contains(PermissionScope.All))
        {
            return true;
        }

        var subject = caller.Subject;
        if (scopes.Count == 0 || subject is null)
        {
            return false;
        }

        var inAssignScope = current is null || Allows(caller, CorePermissions.WorkItemsAssign, current);
        var ownsResultingGroup = newGroup is not null && scopes.Contains(PermissionScope.Group) && caller.Groups.Contains(newGroup);

        if (!string.Equals(newGroup, current?.AssignmentGroup, StringComparison.Ordinal) && !(ownsResultingGroup && inAssignScope))
        {
            return false;
        }

        if (string.Equals(newAssignee, current?.AssigneeSubject, StringComparison.Ordinal))
        {
            return true;
        }

        if (string.Equals(newAssignee, subject, StringComparison.Ordinal))
        {
            return current is null || inAssignScope || Allows(caller, CorePermissions.WorkItemsUpdate, current);
        }

        if (newAssignee is null && string.Equals(current?.AssigneeSubject, subject, StringComparison.Ordinal))
        {
            return true;
        }

        return inAssignScope && ownsResultingGroup;
    }
}
