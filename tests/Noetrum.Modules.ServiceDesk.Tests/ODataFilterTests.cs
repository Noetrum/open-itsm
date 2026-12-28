using System.Text.Json.Nodes;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.OData;

namespace Noetrum.Modules.ServiceDesk.Tests;

public sealed class ODataFilterTests
{
    [Theory]
    [InlineData("Priority eq 1", """{"==":[{"var":"priority"},1]}""")]
    [InlineData("AssigneeId eq null", """{"==":[{"var":"assigneeId"},null]}""")]
    [InlineData("Title eq 'It''s (not) on, or off'", """{"==":[{"var":"title"},"It's (not) on, or off"]}""")]
    [InlineData("Priority ne null and not (Title eq null)", """{"and":[true,{"!":[false]}]}""")]
    [InlineData("ResolvedAt gt null", "false")]
    [InlineData("MajorIncident ne true", """{"!=":[{"var":"majorIncident"},true]}""")]
    [InlineData("CreatedAt ge 2026-01-01T00:00:00+01:00", """{">=":[{"var":"createdAt"},"2025-12-31T23:00:00.0000000+00:00"]}""")]
    [InlineData("CreatedAt lt 2026-01-01", """{"<":[{"var":"createdAt"},"2026-01-01T00:00:00.0000000+00:00"]}""")]
    [InlineData("GroupId eq 01a2bead-1958-74d1-9d38-58cd80c672db", """{"==":[{"var":"assignmentGroupId"},"01a2bead-1958-74d1-9d38-58cd80c672db"]}""")]
    [InlineData("contains(Title,'VPN')", """{"in":["VPN",{"var":"title"}]}""")]
    [InlineData("State in ('New','Active')", """{"in":[{"var":"stateCategory"},["New","Active"]]}""")]
    [InlineData("Priority eq 1 or Priority eq 2 and not (Risk le 2)", """{"or":[{"==":[{"var":"priority"},1]},{"and":[{"==":[{"var":"priority"},2]},{"!":[{"<=":[{"var":"risk"},2]}]}]}]}""")]
    [InlineData("(Priority eq 1 or Priority eq 2) and KnownError eq false", """{"and":[{"or":[{"==":[{"var":"priority"},1]},{"==":[{"var":"priority"},2]}]},{"==":[{"var":"knownError"},false]}]}""")]
    public void Filters_become_the_lists_own(string filter, string expected)
    {
        var rule = ODataFilter.ToJsonLogic(filter);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), JsonNode.Parse(rule)), rule);
        Assert.True(WorkItemFilter.TryParse(rule, DateTimeOffset.UnixEpoch, out _, out var error), error);
    }

    [Theory]
    [InlineData("", 400)]
    [InlineData("Priority", 400)]
    [InlineData("Priority eq", 400)]
    [InlineData("Priority eq 1 1", 400)]
    [InlineData("Priority eq 'high'", 400)]
    [InlineData("Priority eq 1.5", 400)]
    [InlineData("Title eq VPN", 400)]
    [InlineData("Title eq 'VPN", 400)]
    [InlineData("(Priority eq 1", 400)]
    [InlineData("Priority in ()", 400)]
    [InlineData("AssigneeId eq me", 400)]
    [InlineData("CreatedAt gt yesterday", 400)]
    [InlineData("contains(Priority,'1')", 400)]
    [InlineData("Description eq 'x'", 400)]
    [InlineData("description eq 'x'", 400)]
    [InlineData("AssigneeName eq 'Ann'", 501)]
    [InlineData("startswith(Title,'VPN')", 501)]
    [InlineData("Priority add 1", 501)]
    public void Anything_else_is_refused(string filter, int status) =>
        Assert.Equal(status, Assert.Throws<ODataException>(() => ODataFilter.ToJsonLogic(filter)).Status);

    [Fact]
    public void Deep_nesting_is_refused_before_it_can_hurt()
    {
        foreach (var filter in new[] { new string('(', 4000), string.Concat(Enumerable.Repeat("not ", 1000)) })
        {
            Assert.Contains("nested", Assert.Throws<ODataException>(() => ODataFilter.ToJsonLogic(filter)).Message, StringComparison.Ordinal);
        }

        Assert.Throws<ODataException>(() => ODataFilter.ToJsonLogic(new string(' ', ODataFilter.MaxLength + 1)));
    }

    [Fact]
    public void Every_filter_and_sort_field_behind_a_column_exists()
    {
        Assert.All(ODataColumn.All.Where(c => c.FilterField is not null), c => Assert.True(WorkItemFilter.TryParse(ODataFilter.ToJsonLogic($"{c.Name} eq null or {c.Name} ne null"), DateTimeOffset.UnixEpoch, out _, out var error), $"{c.Name}: {error}"));
        Assert.All(ODataColumn.All.Where(c => c.SortField is not null), c => Assert.True(WorkItemSort.TryParse(c.SortField, out _), c.Name));
    }
}
