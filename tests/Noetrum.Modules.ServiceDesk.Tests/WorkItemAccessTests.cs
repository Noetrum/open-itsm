using Noetrum.Authorization;
using Noetrum.Modules.ServiceDesk.Domain;

namespace Noetrum.Modules.ServiceDesk.Tests;

public sealed class WorkItemAccessTests
{
    private static readonly WorkItem AlicesItem = Actors.Item(requester: Ids.Alice);
    private static readonly WorkItem NetworkItem = Actors.Item(requester: Ids.Carol, group: Ids.Network);
    private static readonly WorkItem AssignedToBob = Actors.Item(requester: Ids.Carol, group: Ids.Database, assignee: Ids.Bob);
    private static readonly WorkItem FiledForAlice = Actors.Item(requester: Ids.Alice, createdBy: Ids.Bob);
    private static readonly WorkItem[] All = [AlicesItem, NetworkItem, AssignedToBob, FiledForAlice];

    private static WorkItem[] Visible(Actor actor, string permission = CorePermissions.WorkItemsRead) =>
        [.. All.AsQueryable().Where(WorkItemAccess.Filter(actor, permission))];

    [Fact]
    public void Self_service_sees_items_they_requested_or_created()
    {
        Assert.Equal([AlicesItem, FiledForAlice], Visible(Actors.Person(Ids.Alice)));
        Assert.Equal([FiledForAlice], Visible(Actors.Person(Ids.Bob)));
    }

    [Fact]
    public void Agent_sees_own_group_and_assigned_items()
    {
        var bob = Actors.Person(Ids.Bob, BuiltInRoles.Agent, Ids.Network);

        Assert.Equal([NetworkItem, AssignedToBob, FiledForAlice], Visible(bob));
    }

    [Fact]
    public void Agent_cannot_update_items_they_only_created()
    {
        var bob = Actors.Person(Ids.Bob, BuiltInRoles.Agent, Ids.Network);

        Assert.Equal([NetworkItem, AssignedToBob], Visible(bob, CorePermissions.WorkItemsUpdate));
    }

    [Fact]
    public void Desk_manager_and_auditor_see_everything()
    {
        Assert.Equal(All, Visible(Actors.Person(Ids.Mia, BuiltInRoles.ServiceDeskManager)));
        Assert.Equal(All, Visible(Actors.Person(Ids.Mia, BuiltInRoles.Auditor)));
    }

    [Fact]
    public void Configuration_and_security_admins_have_no_record_access_beyond_self_service()
    {
        Assert.Empty(Visible(Actors.Person(Ids.Lee, BuiltInRoles.ConfigurationAdmin, Ids.Network)));
        Assert.Empty(Visible(Actors.Person(Ids.Lee, BuiltInRoles.SecurityAdmin, Ids.Network)));
    }

    [Fact]
    public void Actor_without_person_sees_nothing_unless_scope_is_all()
    {
        Assert.Empty(Visible(Actors.WithoutPerson(BuiltInRoles.Agent)));
        Assert.Equal(All, Visible(Actors.WithoutPerson(BuiltInRoles.ServiceDeskManager)));
    }

    [Fact]
    public void Nobody_sees_nothing() => Assert.Empty(Visible(Actor.Nobody));

    [Fact]
    public void Self_service_cannot_assign_at_all()
    {
        var alice = Actors.Person(Ids.Alice, groups: Ids.Network);

        Assert.False(WorkItemAccess.CanAssign(alice, current: null, Ids.Network, null));
        Assert.False(WorkItemAccess.CanAssign(alice, current: null, Ids.Network, Ids.Alice));
        Assert.False(WorkItemAccess.CanAssign(alice, AlicesItem, null, Ids.Alice));
    }

    [Fact]
    public void Agent_takes_and_releases_items()
    {
        var bob = Actors.Person(Ids.Bob, BuiltInRoles.Agent, Ids.Network, Ids.Database);

        Assert.True(WorkItemAccess.CanAssign(bob, NetworkItem, Ids.Network, Ids.Bob));
        Assert.True(WorkItemAccess.CanAssign(bob, AssignedToBob, Ids.Database, null));
        Assert.False(WorkItemAccess.CanAssign(bob, NetworkItem, Ids.Network, Ids.Carol));
        Assert.False(WorkItemAccess.CanAssign(bob, AlicesItem, null, Ids.Bob));
    }

    [Fact]
    public void Agent_routes_items_they_can_work_on_to_any_team_unassigned()
    {
        var bob = Actors.Person(Ids.Bob, BuiltInRoles.Agent, Ids.Network, Ids.Database);

        Assert.True(WorkItemAccess.CanAssign(bob, NetworkItem, Ids.Hr, null));
        Assert.True(WorkItemAccess.CanAssign(bob, NetworkItem, Ids.Database, null));
        Assert.True(WorkItemAccess.CanAssign(bob, AssignedToBob, Ids.Hr, null));
    }

    [Fact]
    public void Routing_never_picks_the_receiving_teams_person_or_drops_the_team()
    {
        var bob = Actors.Person(Ids.Bob, BuiltInRoles.Agent, Ids.Network);

        Assert.False(WorkItemAccess.CanAssign(bob, NetworkItem, Ids.Hr, Ids.Carol));
        Assert.False(WorkItemAccess.CanAssign(bob, NetworkItem, Ids.Hr, Ids.Bob));
        Assert.False(WorkItemAccess.CanAssign(bob, NetworkItem, null, null));
    }

    [Fact]
    public void Agent_cannot_route_items_they_cannot_work_on()
    {
        var bob = Actors.Person(Ids.Bob, BuiltInRoles.Agent, Ids.Network);

        Assert.False(WorkItemAccess.CanAssign(bob, AlicesItem, Ids.Hr, null));
        Assert.False(WorkItemAccess.CanAssign(bob, FiledForAlice, Ids.Hr, null));
    }

    [Fact]
    public void Agent_creates_items_routed_to_any_team_or_assigned_to_themselves()
    {
        var bob = Actors.Person(Ids.Bob, BuiltInRoles.Agent, Ids.Network);

        Assert.True(WorkItemAccess.CanAssign(bob, current: null, Ids.Network, Ids.Bob));
        Assert.True(WorkItemAccess.CanAssign(bob, current: null, Ids.Network, null));
        Assert.True(WorkItemAccess.CanAssign(bob, current: null, Ids.Hr, null));
        Assert.False(WorkItemAccess.CanAssign(bob, current: null, Ids.Network, Ids.Carol));
        Assert.False(WorkItemAccess.CanAssign(bob, current: null, Ids.Hr, Ids.Bob));
    }

    [Fact]
    public void Team_lead_assigns_within_their_groups()
    {
        var lee = Actors.Person(Ids.Lee, BuiltInRoles.TeamLead, Ids.Network, Ids.Database);

        Assert.True(WorkItemAccess.CanAssign(lee, NetworkItem, Ids.Network, Ids.Bob));
        Assert.True(WorkItemAccess.CanAssign(lee, NetworkItem, Ids.Database, null));
        Assert.True(WorkItemAccess.CanAssign(lee, current: null, Ids.Network, Ids.Bob));
        Assert.True(WorkItemAccess.CanAssign(lee, NetworkItem, Ids.Hr, null));
        Assert.False(WorkItemAccess.CanAssign(lee, NetworkItem, Ids.Hr, Ids.Carol));
        Assert.False(WorkItemAccess.CanAssign(lee, NetworkItem, null, null));
        Assert.False(WorkItemAccess.CanAssign(lee, AlicesItem, Ids.Network, null));
    }

    [Fact]
    public void Desk_manager_assigns_anything()
    {
        var mia = Actors.Person(Ids.Mia, BuiltInRoles.ServiceDeskManager);

        Assert.True(WorkItemAccess.CanAssign(mia, AlicesItem, Ids.Hr, Ids.Carol));
        Assert.True(WorkItemAccess.CanAssign(mia, current: null, null, null));
    }
}
