using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.ServiceDesk.Tests;

public sealed class WorkItemTests
{
    [Fact]
    public void New_item_starts_in_the_initial_status()
    {
        var item = Callers.Item();

        Assert.Equal(WorkItemLifecycle.New, item.Status);
        Assert.Equal(StateCategory.New, item.StateCategory);
        Assert.Equal(Callers.Now, item.UpdatedAt);
        Assert.Empty(item.Ext);
    }

    [Fact]
    public void Resolving_then_closing_keeps_the_resolution_time()
    {
        var item = Callers.Item();
        var resolved = Callers.Now.AddHours(1);
        var closed = Callers.Now.AddDays(3);

        item.SetStatus(WorkItemLifecycle.Resolved, resolved);
        item.SetStatus(WorkItemLifecycle.Closed, closed);

        Assert.Equal(resolved, item.ResolvedAt);
        Assert.Equal(closed, item.ClosedAt);
        Assert.Equal(StateCategory.Closed, item.StateCategory);
    }

    [Fact]
    public void Reopening_clears_the_resolution()
    {
        var item = Callers.Item();
        item.SetStatus(WorkItemLifecycle.Resolved, Callers.Now);

        item.SetStatus(WorkItemLifecycle.InProgress, Callers.Now.AddHours(1));

        Assert.Null(item.ResolvedAt);
        Assert.Equal(StateCategory.Active, item.StateCategory);
    }

    [Fact]
    public void Unknown_status_is_rejected() =>
        Assert.Throws<ArgumentException>(() => Callers.Item().SetStatus("bogus", Callers.Now));

    [Theory]
    [InlineData("incident", 42, "INC000042")]
    [InlineData("service_request", 1, "REQ000001")]
    [InlineData("change", 1234567, "CHG1234567")]
    [InlineData("work_item", 7, "WI000007")]
    public void Display_number_uses_the_core_type_prefix(string coreType, long number, string expected) =>
        Assert.Equal(expected, WorkItem.FormatNumber(coreType, number));
}
