using Noetrum.Expressions.Queries;

namespace Noetrum.Expressions.Tests;

public sealed class SearchTextTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 30, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Me = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Ada = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static readonly SearchField[] Fields =
    [
        new("typeKey", SearchFieldKind.Choice, ["type"], [new("incident", "Incident", ["incident", "security_incident"]), new("problem", "Problem")]),
        new("status", SearchFieldKind.Choice, ["status"], [new("in_progress", "In progress"), new("closed", "Closed")]),
        new("priority", SearchFieldKind.Number, ["priority"], [new("1", "P1")]),
        new("ext.manufacturer", SearchFieldKind.Text, "manufacturer", "Manufacturer"),
        new("ext.os", SearchFieldKind.Text, "os", "Operating system"),
        new("ext.regions", SearchFieldKind.MultiChoice, ["regions"], [new("emea", "Europe"), new("apac", "Asia")]),
        new("ext.vip", SearchFieldKind.Boolean, "vip"),
        new("ext.expires_on", SearchFieldKind.Date, "expires"),
        new("updatedAt", SearchFieldKind.DateTime, "updated"),
        new("assigneeId", SearchFieldKind.Person, "assignee"),
        new("groupId", SearchFieldKind.Group, "group"),

        // One name, two kinds: administrators may do this on unrelated types.
        new("ext.size", SearchFieldKind.Number, "size"),
        new("ext.size", SearchFieldKind.Choice, ["size"], [new("large", "Large")]),

        // One name for the fields of two types.
        new("ext.laptop_site", SearchFieldKind.Text, "site"),
        new("ext.server_site", SearchFieldKind.Text, "site"),
        new("ext.language", SearchFieldKind.Choice, ["language"], [new("c", "C"), new("cpp", "C++"), new("csharp", "C#")]),
        new("ext.approver", SearchFieldKind.Person, "approver") { HidesNames = true },
        new("ext.reviewers", SearchFieldKind.Group, "reviewers") { HidesNames = true },

        // Types that spell the same choice differently.
        new("ext.phase", SearchFieldKind.Choice, ["phase"], [new("on_hold", "On hold"), new("onhold", "On-hold"), new("done", "Done")]),
    ];

    private static string Filter(string text, string zone = "UTC")
    {
        var parsed = SearchText.Parse(text, Fields);
        var names = new SearchNames(Me, new Dictionary<string, IReadOnlyList<Guid>> { ["ada"] = [Ada], ["nobody"] = [], ["an"] = [Ada, Me, Guid.Empty] }, new Dictionary<string, IReadOnlyList<Guid>>(), MaxMatches: 2);
        return parsed.ToFilter(names, Now, TimeZoneInfo.FindSystemTimeZoneById(zone)).ToJsonString().Replace("\\u003C", "<", StringComparison.Ordinal).Replace("\\u003E", ">", StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("watcher:me", true)]
    [InlineData("-watcher:me", false)]
    [InlineData("watched_by!=ME", false)]
    [InlineData("-watched_by!=me", true)]
    public void Conditions_about_the_searcher_alone_are_taken_out(string text, bool expected)
    {
        var watcher = new SearchField("watcher", SearchFieldKind.Person, "watcher", "watched by");
        var parsed = SearchText.Parse($"{text} priority:1 printer", [.. Fields, watcher]);
        Assert.Equal([expected], parsed.TakeMine(watcher));
        Assert.Empty(parsed.TakeMine(watcher));
        Assert.Equal(("printer", true), (parsed.Words, parsed.HasConditions));
        Assert.Equal("""{"and":[{"==":[{"var":"priority"},1]}]}""", parsed.ToFilter(new SearchNames(Me, new Dictionary<string, IReadOnlyList<Guid>>(), new Dictionary<string, IReadOnlyList<Guid>>(), MaxMatches: 2), Now, TimeZoneInfo.Utc).ToJsonString());
    }

    [Theory]
    [InlineData("watcher:ada")]
    [InlineData("watcher:me,ada")]
    [InlineData("watcher:none")]
    [InlineData("watcher:\"me\"")]
    [InlineData("watcher>me")]
    public void They_answer_for_nobody_else(string text)
    {
        var watcher = new SearchField("watcher", SearchFieldKind.Person, "watcher");
        Assert.Throws<JsonLogicException>(() => SearchText.Parse(text, [.. Fields, watcher]).TakeMine(watcher));
    }

    [Theory]
    [InlineData("type:incident", """{"in":[{"var":"typeKey"},["incident","security_incident"]]}""")]
    [InlineData("TYPE:Problem", """{"in":[{"var":"typeKey"},["problem"]]}""")]
    [InlineData("-status:closed", """{"!":[{"in":[{"var":"status"},["closed"]]}]}""")]
    [InlineData("status!=closed", """{"!":[{"in":[{"var":"status"},["closed"]]}]}""")]
    [InlineData("status:in-progress", """{"in":[{"var":"status"},["in_progress"]]}""")]
    [InlineData("status:\"In progress\"", """{"in":[{"var":"status"},["in_progress"]]}""")]
    [InlineData("Manufacturer:Apple", """{"contains":[{"var":"ext.manufacturer"},"Apple"]}""")]
    [InlineData("manufacturer=\"Apple, Inc.\"", """{"==":[{"var":"ext.manufacturer"},"Apple, Inc."]}""")]
    [InlineData("manufacturer:Apple,Dell", """{"or":[{"contains":[{"var":"ext.manufacturer"},"Apple"]},{"contains":[{"var":"ext.manufacturer"},"Dell"]}]}""")]
    [InlineData("operating_system:linux", """{"contains":[{"var":"ext.os"},"linux"]}""")]
    [InlineData("manufacturer:none", """{"==":[{"var":"ext.manufacturer"},null]}""")]
    [InlineData("manufacturer:*", """{"!=":[{"var":"ext.manufacturer"},null]}""")]
    [InlineData("manufacturer:\"none\"", """{"contains":[{"var":"ext.manufacturer"},"none"]}""")]
    [InlineData("priority<=2", """{"<=":[{"var":"priority"},2]}""")]
    [InlineData("priority:P1", """{"==":[{"var":"priority"},1]}""")]
    [InlineData("priority:1..3", """{"and":[{">=":[{"var":"priority"},1]},{"<=":[{"var":"priority"},3]}]}""")]
    [InlineData("regions:europe", """{"in":["emea",{"var":"ext.regions"}]}""")]
    [InlineData("vip:yes", """{"==":[{"var":"ext.vip"},true]}""")]
    [InlineData("assignee:me", """{"in":[{"var":"assigneeId"},["11111111-1111-1111-1111-111111111111"]]}""")]
    [InlineData("assignee:ada", """{"in":[{"var":"assigneeId"},["22222222-2222-2222-2222-222222222222"]]}""")]
    [InlineData("assignee:nobody", """{"in":[{"var":"assigneeId"},[]]}""")]
    [InlineData("updated:2026-12-01", """{"and":[{">=":[{"var":"updatedAt"},"2026-12-01T00:00:00Z"]},{"<":[{"var":"updatedAt"},"2026-12-02T00:00:00Z"]}]}""")]
    [InlineData("updated>yesterday", """{">=":[{"var":"updatedAt"},"2026-12-30T00:00:00Z"]}""")]
    [InlineData("updated<=2026-12-01", """{"<":[{"var":"updatedAt"},"2026-12-02T00:00:00Z"]}""")]
    [InlineData("updated:7d", """{"and":[{">=":[{"var":"updatedAt"},{"ago":[7,"days"]}]},{"<=":[{"var":"updatedAt"},{"ago":[0,"days"]}]}]}""")]
    [InlineData("updated>7d", """{"<":[{"var":"updatedAt"},{"ago":[7,"days"]}]}""")]
    [InlineData("expires:+30d", """{"and":[{">=":[{"var":"ext.expires_on"},"2026-12-30"]},{"<=":[{"var":"ext.expires_on"},"2027-01-29"]}]}""")]
    [InlineData("expires>2w", """{"<":[{"var":"ext.expires_on"},"2026-12-16"]}""")]
    [InlineData("expires<2027-01-01", """{"<":[{"var":"ext.expires_on"},"2027-01-01"]}""")]
    [InlineData("size:large", """{"in":[{"var":"ext.size"},["large"]]}""")]
    [InlineData("size:4,large", """{"or":[{"==":[{"var":"ext.size"},4]},{"in":[{"var":"ext.size"},["large"]]}]}""")]
    [InlineData("size:none", """{"==":[{"var":"ext.size"},null]}""")]
    [InlineData("site:none", """{"and":[{"==":[{"var":"ext.laptop_site"},null]},{"==":[{"var":"ext.server_site"},null]}]}""")]
    [InlineData("site:*", """{"or":[{"!=":[{"var":"ext.laptop_site"},null]},{"!=":[{"var":"ext.server_site"},null]}]}""")]
    [InlineData("language:C", """{"in":[{"var":"ext.language"},["c"]]}""")]
    [InlineData("phase:on_hold", """{"in":[{"var":"ext.phase"},["on_hold","onhold"]]}""")]
    [InlineData("phase:On-hold", """{"in":[{"var":"ext.phase"},["on_hold","onhold"]]}""")]
    [InlineData("reviewers:22222222-2222-2222-2222-222222222222", """{"in":[{"var":"ext.reviewers"},["22222222-2222-2222-2222-222222222222"]]}""")]
    [InlineData("language:c++", """{"in":[{"var":"ext.language"},["cpp"]]}""")]
    [InlineData("approver:me", """{"in":[{"var":"ext.approver"},["11111111-1111-1111-1111-111111111111"]]}""")]
    [InlineData("approver:22222222-2222-2222-2222-222222222222", """{"in":[{"var":"ext.approver"},["22222222-2222-2222-2222-222222222222"]]}""")]
    [InlineData("size:4", """{"==":[{"var":"ext.size"},4]}""")]
    public void A_condition_becomes_a_filter(string text, string expected)
    {
        Assert.Equal($$"""{"and":[{{expected}}]}""", Filter(text));
        Assert.Equal("", SearchText.Parse(text, Fields).Words);
    }

    // At 09:00 UTC on the 30th it's still the 29th in Pago Pago (UTC-11).
    [Theory]
    [InlineData("updated:2026-07-01", "America/New_York", """{"and":[{">=":[{"var":"updatedAt"},"2026-07-01T04:00:00Z"]},{"<":[{"var":"updatedAt"},"2026-07-02T04:00:00Z"]}]}""")]
    [InlineData("updated:today", "Pacific/Pago_Pago", """{"and":[{">=":[{"var":"updatedAt"},"2026-12-29T11:00:00Z"]},{"<":[{"var":"updatedAt"},"2026-12-30T11:00:00Z"]}]}""")]
    [InlineData("updated>=today", "Asia/Kolkata", """{">=":[{"var":"updatedAt"},"2026-12-29T18:30:00Z"]}""")]
    [InlineData("expires:today", "Pacific/Pago_Pago", """{"and":[{">=":[{"var":"ext.expires_on"},"2026-12-29"]},{"<":[{"var":"ext.expires_on"},"2026-12-30"]}]}""")]
    [InlineData("expires<=+1d", "Pacific/Pago_Pago", """{"and":[{">=":[{"var":"ext.expires_on"},"2026-12-29"]},{"<=":[{"var":"ext.expires_on"},"2026-12-30"]}]}""")]
    [InlineData("updated:7d", "Asia/Kolkata", """{"and":[{">=":[{"var":"updatedAt"},{"ago":[7,"days"]}]},{"<=":[{"var":"updatedAt"},{"ago":[0,"days"]}]}]}""")]
    public void Days_are_those_of_the_searcher(string text, string zone, string expected) => Assert.Equal($$"""{"and":[{{expected}}]}""", Filter(text, zone));

    [Theory]
    [InlineData("vpn down")]
    [InlineData("  \"exact phrase\" -word or other ")]
    [InlineData("ORA:1234 failed")]
    [InlineData("https://example.org/a?b=c")]
    [InlineData("\"type:incident\"")]
    [InlineData("type: incident")]
    [InlineData("type:")]
    [InlineData("\"unfinished type:incident")]
    [InlineData("::=<>")]
    public void Text_without_conditions_is_passed_on_as_it_is(string text)
    {
        var parsed = SearchText.Parse(text, Fields);
        Assert.False(parsed.HasConditions);
        Assert.Equal(text.Trim(), parsed.Words);
    }

    [Fact]
    public void Words_and_conditions_mix_in_any_order()
    {
        var parsed = SearchText.Parse("printer type:incident \"paper jam\" or tray priority<3 -ink", Fields);
        Assert.Equal("printer \"paper jam\" or tray -ink", parsed.Words);
        Assert.StartsWith("""{"and":[{"in":""", Filter("printer type:incident priority<3"), StringComparison.Ordinal);
    }

    [Fact]
    public void Names_to_look_up_are_listed_once_and_without_keywords()
    {
        var parsed = SearchText.Parse("assignee:ada,me,none -assignee:ada group:\"Service desk\"", Fields);
        Assert.Equal(["ada"], parsed.People);
        Assert.Equal(["Service desk"], parsed.Groups);
    }

    [Theory]
    [InlineData("status:open", "no value 'open'")]
    [InlineData("priority:high", "is a number")]
    [InlineData("vip:maybe", "yes or no")]
    [InlineData("updated:soon", "is a date")]
    [InlineData("updated:99999999999d", "too long")]
    [InlineData("expires:+99999999d", "too long")]
    [InlineData("manufacturer>Apple", "can't be compared")]
    [InlineData("size:huge", "is a number")]
    [InlineData("assignee:an", "matches more than 2 names")]
    [InlineData("-assignee:an", "matches more than 2 names")]
    [InlineData("approver:ada", "can't look people up")]
    [InlineData("reviewers:net", "can't look groups up")]
    [InlineData("group:me", "write the group's name")]
    [InlineData("approver:\"me\"", "can't look people up")]
    public void A_value_that_doesnt_fit_is_explained(string text, string message) =>
        Assert.Contains(message, Assert.Throws<JsonLogicException>(() => Filter(text)).Message, StringComparison.Ordinal);

    [Theory]
    [InlineData("type:incident or type:problem")]
    [InlineData("printer or type:problem")]
    [InlineData("type:problem OR printer")]
    public void Or_between_conditions_is_refused_rather_than_misread(string text) =>
        Assert.Contains("commas", Assert.Throws<JsonLogicException>(() => SearchText.Parse(text, Fields)).Message, StringComparison.Ordinal);

    [Fact]
    public void Names_the_caller_may_not_see_arent_looked_up() => Assert.Empty(SearchText.Parse("approver:ada,me", Fields).People.Concat(SearchText.Parse("reviewers:net", Fields).Groups));

    [Fact]
    public void Only_so_many_people_and_groups_can_be_named()
    {
        Assert.Equal(9, SearchText.Parse("assignee:a,b,c,d,e,f,g,h,i,me,none group:x", Fields).People.Count);
        foreach (var tooMany in new[] { "assignee:a,b,c,d,e,f,g,h,i,j group:x", string.Concat(Enumerable.Repeat("assignee:a ", 11)) })
        {
            Assert.Contains("at most 10", Assert.Throws<JsonLogicException>(() => SearchText.Parse(tooMany, Fields)).Message, StringComparison.Ordinal);
        }
    }
}
