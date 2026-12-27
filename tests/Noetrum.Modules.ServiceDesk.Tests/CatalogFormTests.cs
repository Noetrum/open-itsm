using System.Text.Json.Nodes;
using Noetrum.Modules.ServiceDesk.Application;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;

namespace Noetrum.Modules.ServiceDesk.Tests;

/// <summary>What questions a catalog item may ask, and what counts as an answer to them.</summary>
public sealed class CatalogFormTests
{
    private static CatalogQuestion Choice(string key, params string[] options) => new(key, key, CatalogQuestionType.Choice, Options: options);

    private static Dictionary<string, string[]> Check(params CatalogQuestion?[] questions)
    {
        var errors = new Dictionary<string, string[]>();
        CatalogForm.CheckQuestions(questions, errors);
        return errors;
    }

    private static (List<CatalogAnswer> Answers, Dictionary<string, List<string>> Errors) Read(string answers, params CatalogQuestion[] questions)
    {
        var errors = new Dictionary<string, List<string>>();
        var offered = questions.Select(q => new CatalogOfferQuestionDto(
            q.Key, q.Label, q.Type, q.Required, q.Help, [.. (q.Options ?? []).Select(o => new CatalogOptionDto(o, o.ToUpperInvariant()))], q.ShowWhen)).ToList();
        return (CatalogForm.Read(offered, JsonNode.Parse(answers)!.AsObject(), errors), errors);
    }

    [Fact]
    public void Well_formed_questions_pass() =>
        Assert.Empty(Check(
            Choice("model", "standard", "performance"),
            new CatalogQuestion("reason", "Why?", CatalogQuestionType.LongText, Required: true, ShowWhen: new("model", ["performance"])),
            new CatalogQuestion("dock", "Dock?", CatalogQuestionType.YesNo),
            new CatalogQuestion("screens", "Screens", CatalogQuestionType.WholeNumber, ShowWhen: new("dock", ["true"])),
            new CatalogQuestion("site", "Site", CatalogQuestionType.Choice, ListKey: "location")));

    [Fact]
    public void Sample_items_ask_well_formed_questions() => Assert.All(CatalogSampleData.Items, item => Assert.Empty(Check(item.Questions)));

    public static TheoryData<string, CatalogQuestion?> BadQuestions => new()
    {
        { "question is required", null },
        { "question key must be", new CatalogQuestion("Bad Key", "x", CatalogQuestionType.Text) },
        { "already has the key", new CatalogQuestion("first", "x", CatalogQuestionType.Text) },
        { "needs a label", new CatalogQuestion("q2", "  ", CatalogQuestionType.Text) },
        { "on one line", new CatalogQuestion("q2", "x\0", CatalogQuestionType.Text) },
        { "on one line", Choice("q2", "a\0") },
        { "help text can be at most", new CatalogQuestion("q2", "x", CatalogQuestionType.Text, Help: new string('h', CatalogQuestion.HelpMaxLength + 1)) },
        { "Type must be one of", new CatalogQuestion("q2", "x", (CatalogQuestionType)99) },
        { "options, or a value list", new CatalogQuestion("q2", "x", CatalogQuestionType.Choice) },
        { "not both", new CatalogQuestion("q2", "x", CatalogQuestionType.Choice, Options: ["a"], ListKey: "location") },
        { "may appear once", Choice("q2", "a", " a ") },
        { "needs text", Choice("q2", "a", " ") },
        { "must name a question above", new CatalogQuestion("q2", "x", CatalogQuestionType.Text, ShowWhen: new("later", ["a"])) },
        { "must name a question above", new CatalogQuestion("q2", "x", CatalogQuestionType.Text, ShowWhen: new("q2", ["a"])) },
        { "at least one answer", new CatalogQuestion("q2", "x", CatalogQuestionType.Text, ShowWhen: new("first", [])) },
        { "isn't an answer to", new CatalogQuestion("q2", "x", CatalogQuestionType.Text, ShowWhen: new("first", ["nope"])) },
    };

    [Theory]
    [MemberData(nameof(BadQuestions))]
    public void Malformed_questions_are_refused_with_the_reason(string expected, CatalogQuestion? question)
    {
        var errors = Check(Choice("first", "a", "b"), question);
        Assert.Contains(expected, Assert.Single(errors["questions[1]"]), StringComparison.Ordinal);
    }

    [Fact]
    public void Show_when_depends_only_on_yes_no_and_choices()
    {
        var errors = Check(new CatalogQuestion("notes", "Notes", CatalogQuestionType.Text), new CatalogQuestion("q2", "x", CatalogQuestionType.Text, ShowWhen: new("notes", ["a"])));
        Assert.Contains("yes/no or choice", Assert.Single(errors["questions[1]"]), StringComparison.Ordinal);
    }

    [Fact]
    public void The_number_of_questions_is_capped() =>
        Assert.Contains("questions", Check([.. Enumerable.Range(0, CatalogItem.MaxQuestions + 1).Select(i => new CatalogQuestion($"q{i}x", "x", CatalogQuestionType.Text))]).Keys);

    [Theory]
    [InlineData(CatalogQuestionType.Text, "\"  Bob  \"", "Bob")]
    [InlineData(CatalogQuestionType.LongText, "\"one\\ntwo\"", "one\ntwo")]
    [InlineData(CatalogQuestionType.WholeNumber, "12", "12")]
    [InlineData(CatalogQuestionType.YesNo, "false", "No")]
    [InlineData(CatalogQuestionType.Date, "\"2027-02-28\"", "2027-02-28")]
    [InlineData(CatalogQuestionType.Choice, "\"a\"", "A")]
    [InlineData(CatalogQuestionType.MultiChoice, "[\"b\",\"a\"]", "A, B")]
    public void Answers_are_read_by_type(CatalogQuestionType type, string answer, string text)
    {
        var (answers, errors) = Read($$"""{"q1":{{answer}}}""", new CatalogQuestion("q1", "Q", type, Required: true, Options: ["a", "b"]));
        Assert.Empty(errors);
        Assert.Equal(text, Assert.Single(answers).Text);
    }

    [Theory]
    [InlineData(CatalogQuestionType.Text, "5")]
    [InlineData(CatalogQuestionType.Text, "\"two\\nlines\"")]
    [InlineData(CatalogQuestionType.WholeNumber, "\"12\"")]
    [InlineData(CatalogQuestionType.WholeNumber, "1.5")]
    [InlineData(CatalogQuestionType.WholeNumber, "9007199254740992")]
    [InlineData(CatalogQuestionType.WholeNumber, "1e400")]
    [InlineData(CatalogQuestionType.YesNo, "\"true\"")]
    [InlineData(CatalogQuestionType.Date, "\"2027-02-30\"")]
    [InlineData(CatalogQuestionType.Choice, "\"c\"")]
    [InlineData(CatalogQuestionType.Choice, "{\"a\":1}")]
    [InlineData(CatalogQuestionType.MultiChoice, "\"a\"")]
    [InlineData(CatalogQuestionType.MultiChoice, "[\"a\",\"c\"]")]
    [InlineData(CatalogQuestionType.MultiChoice, "[null]")]
    public void Wrong_answers_are_refused(CatalogQuestionType type, string answer)
    {
        var (answers, errors) = Read($$"""{"q1":{{answer}}}""", new CatalogQuestion("q1", "Q", type, Options: ["a", "b"]));
        Assert.Empty(answers);
        Assert.Contains("answers.q1", errors.Keys);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"q1":null}""")]
    [InlineData("""{"q1":"  "}""")]
    [InlineData("""{"q1":[]}""")]
    public void Required_questions_need_an_answer(string answers) =>
        Assert.Contains("is required", Assert.Single(Read(answers, new CatalogQuestion("q1", "Q", CatalogQuestionType.Text, Required: true)).Errors["answers.q1"]), StringComparison.Ordinal);

    [Fact]
    public void Questions_nobody_asked_are_refused() =>
        Assert.Contains("answers.extra", Read("""{"extra":"x"}""", new CatalogQuestion("q1", "Q", CatalogQuestionType.Text)).Errors.Keys);

    [Fact]
    public void Hidden_questions_are_not_required_and_their_answers_are_dropped()
    {
        CatalogQuestion[] questions =
        [
            new("dock", "Dock?", CatalogQuestionType.YesNo),
            new("kind", "Kind", CatalogQuestionType.Choice, Required: true, Options: ["usb", "other"], ShowWhen: new("dock", ["true"])),
            new("detail", "Detail", CatalogQuestionType.Text, Required: true, ShowWhen: new("kind", ["other"])),
        ];

        var hidden = Read("""{"dock":false,"kind":"other","detail":"left over"}""", questions);
        Assert.Empty(hidden.Errors);
        Assert.Equal(["dock"], hidden.Answers.Select(a => a.Key));

        // An unanswered question hides what depends on it, however far down.
        Assert.Empty(Read("{}", questions).Errors);

        Assert.Equal(["answers.kind"], Read("""{"dock":true}""", questions).Errors.Keys);
        Assert.Equal(["answers.detail"], Read("""{"dock":true,"kind":"other"}""", questions).Errors.Keys);
        Assert.Equal(["dock", "kind", "detail"], Read("""{"dock":true,"kind":"other","detail":"a hub"}""", questions).Answers.Select(a => a.Key));
    }

    [Fact]
    public void Show_when_matches_any_of_several_choices()
    {
        CatalogQuestion[] questions =
        [
            new("systems", "Systems", CatalogQuestionType.MultiChoice, Options: ["crm", "erp"]),
            new("ledger", "Ledger", CatalogQuestionType.Text, Required: true, ShowWhen: new("systems", ["erp"])),
        ];
        Assert.Empty(Read("""{"systems":["crm"]}""", questions).Errors);
        Assert.Contains("answers.ledger", Read("""{"systems":["crm","erp"]}""", questions).Errors.Keys);
    }
}
