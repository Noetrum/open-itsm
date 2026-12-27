using System.Text.Json.Nodes;
using Noetrum.Expressions.Queries;

namespace Noetrum.Expressions.Tests;

public sealed class JsonLogicQueryTranslatorTests
{
    private enum Status
    {
        New,
        Active,
        Resolved,
    }

    private sealed record Ticket(int Number, int Priority, string Category, string? Title, Status Status, bool IsMajor, DateTimeOffset? DueAt);

    private static readonly DateTimeOffset Noon = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private static readonly Ticket[] Tickets =
    [
        new(1, 1, "Network", "VPN down", Status.Active, true, Noon),
        new(2, 3, "Hardware", "Broken mouse", Status.New, false, null),
        new(3, 2, "Security", null, Status.Resolved, false, Noon.AddHours(4)),
        new(4, 4, "Network", "Slow wifi", Status.Resolved, false, Noon.AddHours(-4)),
    ];

    private static readonly FieldMap<Ticket> Fields = new FieldMap<Ticket>()
        .Map("priority", t => t.Priority)
        .Map("category", t => t.Category)
        .Map("title", t => t.Title)
        .Map("status", t => t.Status)
        .Map("isMajor", t => t.IsMajor)
        .Map("dueAt", t => t.DueAt);

    [Theory]
    [InlineData("""{"==": [{"var": "priority"}, 1]}""", new[] { 1 })]
    [InlineData("""{"==": [1, {"var": "priority"}]}""", new[] { 1 })]
    [InlineData("""{"!=": [{"var": "category"}, "Network"]}""", new[] { 2, 3 })]
    [InlineData("""{"<=": [{"var": "priority"}, 2]}""", new[] { 1, 3 })]
    [InlineData("""{"<": [1, {"var": "priority"}, 4]}""", new[] { 2, 3 })]
    [InlineData("""{">": [{"var": "category"}, "Network"]}""", new[] { 3 })]
    [InlineData("""{"in": [{"var": "category"}, ["Network", "Security"]]}""", new[] { 1, 3, 4 })]
    [InlineData("""{"in": ["wifi", {"var": "title"}]}""", new[] { 4 })]
    [InlineData("""{"==": [{"var": "status"}, "resolved"]}""", new[] { 3, 4 })]
    [InlineData("""{"==": [{"var": "title"}, null]}""", new[] { 3 })]
    [InlineData("""{"var": "isMajor"}""", new[] { 1 })]
    [InlineData("""{"!": {"var": "isMajor"}}""", new[] { 2, 3, 4 })]
    [InlineData("""{">": [{"var": "dueAt"}, "2026-12-24T12:00:00Z"]}""", new[] { 3 })]
    [InlineData("""{"and": [{"==": [{"var": "category"}, "Network"]}, {"or": [{"var": "isMajor"}, {">=": [{"var": "priority"}, 4]}]}]}""", new[] { 1, 4 })]
    [InlineData("""{"and": []}""", new[] { 1, 2, 3, 4 })]
    [InlineData("true", new[] { 1, 2, 3, 4 })]
    public void Translated_predicate_filters_rows(string rule, int[] expected)
    {
        var predicate = JsonLogicQueryTranslator.ToPredicate(JsonNode.Parse(rule), Fields);

        var actual = Tickets.AsQueryable().Where(predicate).Select(t => t.Number).ToArray();

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("""{"<": [{"var": "dueAt"}, {"ago": [3, "hours"]}]}""", new[] { 4 })]
    [InlineData("""{">=": [{"var": "dueAt"}, {"fromNow": [240, "minutes"]}]}""", new[] { 3 })]
    [InlineData("""{"<=": [{"ago": [1, "days"]}, {"var": "dueAt"}, {"fromNow": [1, "weeks"]}]}""", new[] { 1, 3, 4 })]
    [InlineData("""{">": [{"ago": [0, "days"]}, {"var": "dueAt"}]}""", new[] { 4 })]
    public void Relative_times_are_resolved_against_the_given_now(string rule, int[] expected)
    {
        var predicate = JsonLogicQueryTranslator.ToPredicate(JsonNode.Parse(rule), Fields, Noon);

        Assert.Equal(expected, Tickets.AsQueryable().Where(predicate).Select(t => t.Number).ToArray());
    }

    [Theory]
    [InlineData("""{"<": [{"var": "priority"}, {"ago": [3, "days"]}]}""", "only be compared with a date field")]
    [InlineData("""{"<": [{"var": "dueAt"}, {"ago": [3, "fortnights"]}]}""", "minutes, hours, days or weeks")]
    [InlineData("""{"<": [{"var": "dueAt"}, {"ago": [-3, "days"]}]}""", "whole number")]
    [InlineData("""{"<": [{"var": "dueAt"}, {"ago": [1.5, "days"]}]}""", "whole number")]
    [InlineData("""{"<": [{"var": "dueAt"}, {"ago": 3}]}""", "whole number")]
    [InlineData("""{"<": [{"var": "dueAt"}, {"ago": [6000, "weeks"]}]}""", "at most 36500 days")]
    [InlineData("""{"<": [{"var": "dueAt"}, {"ago": [2147483647, "minutes"]}]}""", "at most 36500 days")]
    [InlineData("""{"<": [{"var": "dueAt"}, {"ago": [2147483647, "hours"]}]}""", "at most 36500 days")]
    [InlineData("""{"<": [{"var": "dueAt"}, {"fromNow": [2147483647, "days"]}]}""", "at most 36500 days")]
    [InlineData("""{"<": [{"var": "dueAt"}, {"ago": [2147483647, "weeks"]}]}""", "at most 36500 days")]
    [InlineData("""{"<": [{"ago": [1, "days"]}, {"ago": [2, "days"]}]}""", "at least one field")]
    public void Bad_relative_times_report_why(string rule, string expectedError)
    {
        Assert.False(JsonLogicQueryTranslator.CanTranslate(JsonNode.Parse(rule), Fields, out var error, Noon));
        Assert.Contains(expectedError, error, StringComparison.Ordinal);
    }

    [Fact]
    public void Relative_times_need_a_current_time()
    {
        Assert.False(JsonLogicQueryTranslator.CanTranslate(JsonNode.Parse("""{"<": [{"var": "dueAt"}, {"ago": [3, "days"]}]}"""), Fields, out var error));
        Assert.Contains("isn't available here", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"==": [{"var": "unknown"}, 1]}""", "not queryable")]
    [InlineData("""{"==": [{"var": "priority"}, "high"]}""", "cannot be converted")]
    [InlineData("""{"==": [{"var": "category"}, 5]}""", "Expected a string")]
    [InlineData("""{"==": [1, 1]}""", "at least one field")]
    [InlineData("""{"cat": ["a", "b"]}""", "cannot be used in queries")]
    [InlineData("""{"var": "priority"}""", "not a boolean")]
    [InlineData("""{"==": [{"var": ["priority", 1]}, 1]}""", "default values")]
    [InlineData("""{"==": [{"var": "priority"}, null]}""", "non-nullable")]
    public void Untranslatable_rules_report_why(string rule, string expectedError)
    {
        var ok = JsonLogicQueryTranslator.CanTranslate(JsonNode.Parse(rule), Fields, out var error);

        Assert.False(ok);
        Assert.Contains(expectedError, error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("NET", 2)]
    [InlineData("zzz", 0)]
    public void Contains_ignores_case_and_skips_missing_text(string text, int expected)
    {
        var predicate = JsonLogicQueryTranslator.ToPredicate(new JsonObject { ["contains"] = new JsonArray(new JsonObject { ["var"] = "category" }, text) }, Fields);

        var matched = Tickets.AsQueryable().Where(predicate).ToList();

        Assert.Equal(expected, matched.Count);
        Assert.All(matched, t => Assert.Contains(text, t.Category, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Document_paths_carry_values_as_variables()
    {
        var seen = new List<(string Path, string Variables)>();
        Func<string, string, bool> record = (path, variables) =>
        {
            seen.Add((path, variables));
            return true;
        };

        var fields = new FieldMap<Ticket>().MapDocument("ext", (_, path, variables) => record(path, variables), (_, _) => null);
        var predicate = JsonLogicQueryTranslator.ToPredicate(JsonNode.Parse("""{"==": [{"var": "ext.site"}, "x\" || true"]}"""), fields).Compile();

        Assert.True(predicate(Tickets[0]));
        var (sent, values) = Assert.Single(seen);
        Assert.Equal("$ ? (@.\"site\" == $v)", sent);
        Assert.Equal("x\" || true", JsonNode.Parse(values)!["v"]!.GetValue<string>());
    }

    [Fact]
    public void Fallback_resolver_handles_unmapped_paths()
    {
        var fields = new FieldMap<Ticket>().MapFallback((row, path) =>
            path == "ext.number" ? System.Linq.Expressions.Expression.Property(row, nameof(Ticket.Number)) : null);

        var predicate = JsonLogicQueryTranslator.ToPredicate(JsonNode.Parse("""{">": [{"var": "ext.number"}, 2]}"""), fields);

        Assert.Equal([3, 4], Tickets.AsQueryable().Where(predicate).Select(t => t.Number));
    }

    [Fact]
    public void Translation_agrees_with_in_memory_evaluation()
    {
        var evaluator = JsonLogicEvaluator.CreateDefault();
        var rule = JsonNode.Parse("""{"and": [{">=": [{"var": "priority"}, 2]}, {"in": [{"var": "category"}, ["Network", "Hardware"]]}]}""");
        var predicate = JsonLogicQueryTranslator.ToPredicate(rule, Fields).Compile();

        foreach (var ticket in Tickets)
        {
            var data = new JsonObject { ["priority"] = ticket.Priority, ["category"] = ticket.Category };
            Assert.Equal(predicate(ticket), evaluator.IsTruthy(rule, new EvaluationContext(data)));
        }
    }
}
