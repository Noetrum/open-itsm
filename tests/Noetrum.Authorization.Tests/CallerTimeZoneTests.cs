using Microsoft.AspNetCore.Http;

namespace Noetrum.Authorization.Tests;

public sealed class CallerTimeZoneTests
{
    private static TimeZoneInfo ZoneOf(string? header)
    {
        var request = new DefaultHttpContext().Request;
        if (header is not null)
        {
            request.Headers[CallerTimeZone.HeaderName] = header;
        }

        return CallerTimeZone.Of(request);
    }

    [Theory]
    [InlineData("Europe/London")]
    [InlineData("America/Argentina/Buenos_Aires")]
    [InlineData("Etc/GMT+5")]
    public void A_zone_a_browser_names_is_used(string id) => Assert.Equal(id, ZoneOf(id).Id);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Mars/Olympus")]
    [InlineData("Europe")]
    [InlineData("Europe/")]
    [InlineData("/etc/localtime")]
    [InlineData("/dev/zero")]
    [InlineData("../../../../etc/passwd")]
    [InlineData("Europe/../Europe/London")]
    [InlineData("Europe/London\n")]
    [InlineData("Aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void Anything_else_means_utc(string? id) => Assert.Same(TimeZoneInfo.Utc, ZoneOf(id));

    [Fact]
    public void Other_spellings_of_a_zone_arent_kept()
    {
        Assert.Equal("Europe/Lisbon", ZoneOf("Europe/Lisbon").Id);
        var known = CallerTimeZone.KnownCount;
        foreach (var spelling in new[] { "europe/lisbon", "EUROPE/LISBON", "eUrOpE/lIsBoN" })
        {
            Assert.Equal("Europe/Lisbon", ZoneOf(spelling).Id);
        }

        Assert.Equal(known, CallerTimeZone.KnownCount);
    }
}
