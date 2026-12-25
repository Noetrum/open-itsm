using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.ServiceDesk.Tests;

public sealed class WorkItemTests
{
    [Fact]
    public void New_item_starts_in_the_initial_status()
    {
        var item = Actors.Item();

        Assert.Equal("new", item.Status);
        Assert.Equal(StateCategory.New, item.StateCategory);
        Assert.Equal(Actors.Now, item.UpdatedAt);
        Assert.Empty(item.Ext);
    }

    [Fact]
    public void Resolving_then_closing_keeps_the_resolution_time()
    {
        var item = Actors.Item();
        var resolved = Actors.Now.AddHours(1);
        var closed = Actors.Now.AddDays(3);

        item.SetStatus("resolved", StateCategory.Resolved, resolved);
        item.SetStatus("closed", StateCategory.Closed, closed);

        Assert.Equal(resolved, item.ResolvedAt);
        Assert.Equal(closed, item.ClosedAt);
        Assert.Equal(StateCategory.Closed, item.StateCategory);
    }

    [Fact]
    public void Reopening_clears_the_resolution()
    {
        var item = Actors.Item();
        item.SetStatus("resolved", StateCategory.Resolved, Actors.Now);

        item.SetStatus("in_progress", StateCategory.Active, Actors.Now.AddHours(1));

        Assert.Null(item.ResolvedAt);
        Assert.Equal(StateCategory.Active, item.StateCategory);
    }

    [Fact]
    public void Blank_status_is_rejected() =>
        Assert.Throws<ArgumentException>(() => Actors.Item().SetStatus(" ", StateCategory.Active, Actors.Now));

    [Fact]
    public void Unknown_category_is_rejected() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Actors.Item().SetStatus("in_progress", (StateCategory)99, Actors.Now));

    [Fact]
    public void Item_starts_in_the_status_the_lifecycle_gives_it()
    {
        var item = WorkItem.Create(Guid.CreateVersion7(Actors.Now), "incident", "incident", "t", null, 3, Ids.Alice, Ids.Alice, Actors.Now, null, "triage", StateCategory.Pending);

        Assert.Equal("triage", item.Status);
        Assert.Equal(StateCategory.Pending, item.StateCategory);
    }

    [Theory]
    [InlineData("incident", 42, "INC000042")]
    [InlineData("service_request", 1, "REQ000001")]
    [InlineData("change", 1234567, "CHG1234567")]
    [InlineData("work_item", 7, "WI000007")]
    public void Display_number_uses_the_core_type_prefix(string coreType, long number, string expected) =>
        Assert.Equal(expected, WorkItem.FormatNumber(coreType, number));
}
