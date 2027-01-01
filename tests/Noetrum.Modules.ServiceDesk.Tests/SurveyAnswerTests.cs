using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.ServiceDesk.Tests;

public sealed class SurveyAnswerTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 4, 9, 0, 0, TimeSpan.Zero);

    private static WorkItem Resolved(string coreType)
    {
        var item = WorkItem.Create(Guid.NewGuid(), coreType, coreType, "Printer", null, 3, Guid.NewGuid(), Guid.NewGuid(), Now, null, "new", StateCategory.New);
        item.SetStatus("resolved", StateCategory.Resolved, Now);
        return item;
    }

    [Theory]
    [InlineData("incident", 14, true)]
    [InlineData("service_request", 14, true)]
    [InlineData("incident", 0, false)]
    [InlineData("task", 14, false)]
    [InlineData("problem", 14, false)]
    [InlineData("change", 14, false)]
    public void Incidents_and_requests_can_be_rated_unless_its_turned_off(string coreType, int days, bool expected) =>
        Assert.Equal(expected ? Now.AddDays(days) : null, SurveyAnswer.OpenUntil(Resolved(coreType), days));

    [Fact]
    public void Open_items_and_items_people_handled_themselves_cant_be_rated()
    {
        var item = Resolved("incident");
        item.Assign(null, item.RequesterId);
        Assert.Null(SurveyAnswer.OpenUntil(item, 14));

        item.Assign(null, Guid.NewGuid());
        Assert.NotNull(SurveyAnswer.OpenUntil(item, 14));
        item.SetStatus("in_progress", StateCategory.Active, Now);
        Assert.Null(SurveyAnswer.OpenUntil(item, 14));
    }
}
