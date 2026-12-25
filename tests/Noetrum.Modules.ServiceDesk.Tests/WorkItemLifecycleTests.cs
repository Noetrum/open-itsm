using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.ServiceDesk.Tests;

public sealed class WorkItemLifecycleTests
{
    [Theory]
    [InlineData("new", StateCategory.New)]
    [InlineData("in_progress", StateCategory.Active)]
    [InlineData("on_hold", StateCategory.Pending)]
    [InlineData("resolved", StateCategory.Resolved)]
    [InlineData("closed", StateCategory.Closed)]
    public void Every_status_maps_to_a_state_category(string status, StateCategory expected)
    {
        Assert.True(WorkItemLifecycle.TryGetCategory(status, out var category));
        Assert.Equal(expected, category);
    }

    [Theory]
    [InlineData("new", "in_progress")]
    [InlineData("new", "closed")]
    [InlineData("in_progress", "on_hold")]
    [InlineData("on_hold", "in_progress")]
    [InlineData("resolved", "in_progress")]
    [InlineData("resolved", "closed")]
    public void Allowed_transitions(string from, string to) => Assert.True(WorkItemLifecycle.CanTransition(from, to));

    [Theory]
    [InlineData("in_progress", "new")]
    [InlineData("in_progress", "closed")]
    [InlineData("closed", "in_progress")]
    [InlineData("closed", "new")]
    [InlineData("new", "nonsense")]
    [InlineData("nonsense", "new")]
    public void Disallowed_transitions(string from, string to) => Assert.False(WorkItemLifecycle.CanTransition(from, to));

    [Fact]
    public void Closed_is_terminal() => Assert.Empty(WorkItemLifecycle.NextStatuses(WorkItemLifecycle.Closed));

    [Fact]
    public void Every_transition_target_is_a_known_status()
    {
        foreach (var status in WorkItemLifecycle.Statuses)
        {
            Assert.All(WorkItemLifecycle.NextStatuses(status), next => Assert.True(WorkItemLifecycle.TryGetCategory(next, out _)));
        }
    }
}
