using Noetrum.SharedKernel.Concurrency;

namespace Noetrum.SharedKernel.Tests;

public sealed class EntityTagTests
{
    [Theory]
    [InlineData("\"12\"", true, 12ul)]
    [InlineData(" \"0\" ", true, 0ul)]
    [InlineData("W/\"12\"", false, 0ul)]
    [InlineData("12", false, 0ul)]
    [InlineData("\"12\", \"13\"", false, 0ul)]
    [InlineData("\"-1\"", false, 0ul)]
    [InlineData("\"\"", false, 0ul)]
    [InlineData("*", false, 0ul)]
    [InlineData(null, false, 0ul)]
    public void Parsing_is_strict(string? header, bool ok, ulong expected)
    {
        Assert.Equal(ok, EntityTag.TryParse(header, out var version));
        Assert.Equal(expected, version);
    }

    [Fact]
    public void Format_round_trips()
    {
        Assert.Equal("\"18446744073709551615\"", EntityTag.Format(ulong.MaxValue));
        Assert.True(EntityTag.TryParse(EntityTag.Format(42), out var version));
        Assert.Equal(42u, version);
    }
}
