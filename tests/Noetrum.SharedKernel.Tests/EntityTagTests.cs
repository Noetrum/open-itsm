using Noetrum.SharedKernel.Concurrency;

namespace Noetrum.SharedKernel.Tests;

public sealed class EntityTagTests
{
    [Theory]
    [InlineData("\"12\"", true, 12u)]
    [InlineData(" \"0\" ", true, 0u)]
    [InlineData("W/\"12\"", false, 0u)]
    [InlineData("12", false, 0u)]
    [InlineData("\"12\", \"13\"", false, 0u)]
    [InlineData("\"-1\"", false, 0u)]
    [InlineData("\"\"", false, 0u)]
    [InlineData("*", false, 0u)]
    [InlineData(null, false, 0u)]
    public void Parsing_is_strict(string? header, bool ok, uint expected)
    {
        Assert.Equal(ok, EntityTag.TryParse(header, out var version));
        Assert.Equal(expected, version);
    }

    [Fact]
    public void Format_round_trips()
    {
        Assert.Equal("\"4294967295\"", EntityTag.Format(uint.MaxValue));
        Assert.True(EntityTag.TryParse(EntityTag.Format(42), out var version));
        Assert.Equal(42u, version);
    }
}
