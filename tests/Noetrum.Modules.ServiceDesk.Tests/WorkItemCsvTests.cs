using Noetrum.Modules.ServiceDesk.Application;

namespace Noetrum.Modules.ServiceDesk.Tests;

public sealed class WorkItemCsvTests
{
    [Theory]
    [InlineData("Printer jam", "Printer jam")]
    [InlineData("Jam, again", "\"Jam, again\"")]
    [InlineData("Say \"hi\"", "\"Say \"\"hi\"\"\"")]
    [InlineData("two\nlines", "\"two\nlines\"")]
    [InlineData("=HYPERLINK(\"http://x\")", "\"'=HYPERLINK(\"\"http://x\"\")\"")]
    [InlineData("+1", "'+1")]
    [InlineData("-1", "'-1")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("\tcmd", "'\tcmd")]
    [InlineData("", "")]
    public void Fields_are_quoted_and_never_run_as_formulas(string value, string expected) =>
        Assert.Equal(expected, WorkItemCsv.Field(value));

    [Fact]
    public void Rows_have_a_header_and_times_in_the_given_zone()
    {
        var requester = new PersonRefDto(Guid.NewGuid(), "Ana");
        var item = new WorkItemDto(
            Guid.NewGuid(), "INC000042", "incident", "incident", "VPN down", null, "new", "New", Noetrum.SharedKernel.Domain.StateCategory.New, 2,
            requester, requester, new GroupRefDto(Guid.NewGuid(), "net", "Network"), null,
            new DateTimeOffset(2026, 12, 26, 9, 30, 0, TimeSpan.FromHours(-8)), new DateTimeOffset(2026, 12, 26, 18, 0, 0, TimeSpan.Zero), null, null,
            [], new WorkItemItilDto(null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null));

        var lines = WorkItemCsv.Write([item], TimeZoneInfo.Utc).Split("\r\n");

        Assert.StartsWith("Number,Type,Title,Status,State,Priority,", lines[0], StringComparison.Ordinal);
        Assert.Equal("INC000042,incident,VPN down,New,New,2,Ana,Network,,2026-12-26T17:30:00Z,2026-12-26T18:00:00Z,,", lines[1]);
        Assert.Equal(string.Empty, lines[2]);

        var local = WorkItemCsv.Write([item], TimeZoneInfo.FindSystemTimeZoneById("America/New_York"));
        Assert.Contains(",2026-12-26T12:30:00-05:00,2026-12-26T13:00:00-05:00,,", local, StringComparison.Ordinal);
    }
}
