using Noetrum.Authorization;
using Noetrum.Modules.ServiceDesk.Domain;

namespace Noetrum.Modules.ServiceDesk.Tests;

public sealed class WorkItemAccessTests
{
    private static readonly WorkItem AlicesItem = Callers.Item(requester: "alice", createdBy: "alice");
    private static readonly WorkItem NetworkItem = Callers.Item(requester: "carol", createdBy: "carol", group: "network");
    private static readonly WorkItem AssignedToBob = Callers.Item(requester: "carol", createdBy: "carol", group: "database", assignee: "bob");
    private static readonly WorkItem FiledForAlice = Callers.Item(requester: "alice", createdBy: "bob");
    private static readonly WorkItem[] All = [AlicesItem, NetworkItem, AssignedToBob, FiledForAlice];

    private static WorkItem[] Visible(Caller caller, string permission = CorePermissions.WorkItemsRead) =>
        [.. All.AsQueryable().Where(WorkItemAccess.Filter(caller, permission))];

    [Fact]
    public void Self_service_sees_items_they_requested_or_created()
    {
        Assert.Equal([AlicesItem, FiledForAlice], Visible(Callers.Person("alice")));
        Assert.Equal([FiledForAlice], Visible(Callers.Person("bob")));
    }

    [Fact]
    public void Agent_sees_own_group_and_assigned_items()
    {
        var bob = Callers.Person("bob", BuiltInRoles.Agent, "network");

        Assert.Equal([NetworkItem, AssignedToBob, FiledForAlice], Visible(bob));
    }

    [Fact]
    public void Agent_cannot_update_items_they_only_created()
    {
        var bob = Callers.Person("bob", BuiltInRoles.Agent, "network");

        Assert.Equal([NetworkItem, AssignedToBob], Visible(bob, CorePermissions.WorkItemsUpdate));
    }

    [Fact]
    public void Group_membership_is_exact_and_case_sensitive()
    {
        var bob = Callers.Person("zed", BuiltInRoles.Agent, "Network", "net");

        Assert.Empty(Visible(bob));
    }

    [Fact]
    public void Desk_manager_and_auditor_see_everything()
    {
        Assert.Equal(All, Visible(Callers.Person("mia", BuiltInRoles.ServiceDeskManager)));
        Assert.Equal(All, Visible(Callers.Person("aud", BuiltInRoles.Auditor)));
    }

    [Fact]
    public void Configuration_and_security_admins_have_no_record_access_beyond_self_service()
    {
        Assert.Empty(Visible(Callers.Person("cfg", BuiltInRoles.ConfigurationAdmin)));
        Assert.Empty(Visible(Callers.Person("sec", BuiltInRoles.SecurityAdmin)));
    }

    [Fact]
    public void Caller_without_subject_sees_nothing_unless_scope_is_all()
    {
        Assert.Empty(Visible(Callers.WithoutSubject(BuiltInRoles.Agent)));
        Assert.Equal(All, Visible(Callers.WithoutSubject(BuiltInRoles.ServiceDeskManager)));
    }

    [Fact]
    public void Anonymous_sees_nothing() => Assert.Empty(Visible(Caller.Anonymous));

    [Fact]
    public void Self_service_cannot_assign_at_all()
    {
        var alice = Callers.Person("alice");

        Assert.False(WorkItemAccess.CanAssign(alice, current: null, "network", null));
        Assert.False(WorkItemAccess.CanAssign(alice, current: null, null, "alice"));
        Assert.False(WorkItemAccess.CanAssign(alice, AlicesItem, null, "alice"));
    }

    [Fact]
    public void Agent_can_take_items_assigned_to_them_but_not_route_to_groups()
    {
        var bob = Callers.Person("bob", BuiltInRoles.Agent, "database");

        Assert.True(WorkItemAccess.CanAssign(bob, AssignedToBob, "database", null));
        Assert.False(WorkItemAccess.CanAssign(bob, AssignedToBob, "network", "bob"));
        Assert.False(WorkItemAccess.CanAssign(bob, NetworkItem, "network", "bob"));
        Assert.False(WorkItemAccess.CanAssign(bob, current: null, "database", null));
    }

    [Fact]
    public void Agent_can_take_an_unassigned_item_from_their_group_queue()
    {
        var bob = Callers.Person("bob", BuiltInRoles.Agent, "network");

        Assert.True(WorkItemAccess.CanAssign(bob, NetworkItem, "network", "bob"));
        Assert.False(WorkItemAccess.CanAssign(bob, NetworkItem, "network", "carol"));
        Assert.False(WorkItemAccess.CanAssign(bob, AlicesItem, null, "bob"));
    }

    [Fact]
    public void Agent_may_create_items_assigned_to_themselves_only()
    {
        var bob = Callers.Person("bob", BuiltInRoles.Agent, "database");

        Assert.True(WorkItemAccess.CanAssign(bob, current: null, null, "bob"));
        Assert.False(WorkItemAccess.CanAssign(bob, current: null, null, "carol"));
    }

    [Fact]
    public void Team_lead_assigns_within_their_groups()
    {
        var lead = Callers.Person("lee", BuiltInRoles.TeamLead, "network", "database");

        Assert.True(WorkItemAccess.CanAssign(lead, NetworkItem, "network", "anyone"));
        Assert.True(WorkItemAccess.CanAssign(lead, NetworkItem, "database", null));
        Assert.True(WorkItemAccess.CanAssign(lead, current: null, "network", "anyone"));
        Assert.False(WorkItemAccess.CanAssign(lead, NetworkItem, "hr", null));
        Assert.False(WorkItemAccess.CanAssign(lead, NetworkItem, null, null));
        Assert.False(WorkItemAccess.CanAssign(lead, AlicesItem, "network", null));
    }

    [Fact]
    public void Desk_manager_assigns_anything()
    {
        var mia = Callers.Person("mia", BuiltInRoles.ServiceDeskManager);

        Assert.True(WorkItemAccess.CanAssign(mia, AlicesItem, "hr", "zed"));
        Assert.True(WorkItemAccess.CanAssign(mia, current: null, null, null));
    }
}
