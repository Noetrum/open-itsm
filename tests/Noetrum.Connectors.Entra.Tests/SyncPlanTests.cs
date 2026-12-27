using Noetrum.Client.Models;

namespace Noetrum.Connectors.Entra.Tests;

public sealed class SyncPlanTests
{
    private static EntraUser User(string id, string? manager = null, bool enabled = true, bool guest = false, string? mail = null) =>
        new(id, $"Name {id}", mail, enabled, guest, manager);

    private static SyncPlan Plan(EntraUser[] users, string[]? group = null, bool guests = false, params string[] synced) =>
        SyncPlan.Create(users, group?.ToHashSet(), guests, synced);

    private static DirectoryPersonEntry Entry(SyncPlan plan, string id) => plan.Active.Single(p => p.Subject == id);

    [Fact]
    public void Managers_come_before_the_people_who_report_to_them()
    {
        var plan = Plan([User("c", "b"), User("b", "a"), User("d", "b"), User("a")]);

        var order = plan.Active.Select(p => p.Subject!).ToList();
        Assert.Equal(4, order.Count);
        Assert.All(plan.Active.Where(p => p.ManagerSubject is not null), p => Assert.True(order.IndexOf(p.ManagerSubject!) < order.IndexOf(p.Subject!)));
        Assert.Equal("b", Entry(plan, "c").ManagerSubject);
        Assert.Empty(plan.BrokenLoops);
    }

    [Fact]
    public void A_loop_is_broken_at_the_same_person_whatever_the_order()
    {
        EntraUser[] users = [User("b", "c"), User("c", "a"), User("a", "b"), User("d", "c"), User("self", "self")];

        foreach (var plan in new[] { Plan(users), Plan([.. users.Reverse()]) })
        {
            Assert.Equal(["a"], plan.BrokenLoops);
            Assert.Null(Entry(plan, "a").ManagerSubject);
            Assert.Null(Entry(plan, "self").ManagerSubject);
            Assert.Equal(["a", "c", "c"], [Entry(plan, "c").ManagerSubject, Entry(plan, "b").ManagerSubject, Entry(plan, "d").ManagerSubject]);
            Assert.Equal(5, plan.Active.Count);
        }
    }

    [Fact]
    public void Disabled_accounts_and_people_who_left_are_deactivated_but_only_synced_ones_count()
    {
        var plan = Plan([User("a", "gone"), User("off", enabled: false), User("unknown", enabled: false)], synced: ["a", "off", "gone"]);

        Assert.Equal(["a"], plan.Active.Select(p => p.Subject));
        Assert.Null(Entry(plan, "a").ManagerSubject);
        Assert.Equal(["gone", "off", "unknown"], plan.Inactive.Select(p => p.Subject).Order());
        Assert.All(plan.Inactive, p => Assert.False(p.IsActive));
        Assert.Equal(2, plan.Deactivations);
    }

    [Fact]
    public void Guests_and_people_outside_the_group_are_left_out()
    {
        EntraUser[] users = [User("a"), User("guest", guest: true), User("other")];

        Assert.Equal(["a", "other"], Plan(users).Active.Select(p => p.Subject));
        Assert.Equal(["a", "guest", "other"], Plan(users, guests: true).Active.Select(p => p.Subject));

        var scoped = Plan(users, group: ["a", "guest"], synced: ["a", "other"]);
        Assert.Equal(["a"], scoped.Active.Select(p => p.Subject));
        Assert.Equal(["other"], scoped.Inactive.Select(p => p.Subject));
    }

    [Theory]
    [InlineData("ann@example.test", "ann@example.test")]
    [InlineData("not an address", null)]
    [InlineData(null, null)]
    public void Only_a_valid_address_is_sent(string? mail, string? expected) =>
        Assert.Equal(expected, Entry(Plan([User("a", mail: mail)]), "a").Email);

    [Fact]
    public void Names_are_cut_to_what_Noetrum_stores_and_never_empty()
    {
        var plan = Plan([new EntraUser("a", new string('x', 250), null, true, false, null), new EntraUser("b", " ", null, true, false, null)]);

        Assert.Equal(200, Entry(plan, "a").DisplayName!.Length);
        Assert.Equal("b", Entry(plan, "b").DisplayName);
    }
}
