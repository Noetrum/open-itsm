using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Noetrum.Client.Models;

namespace Noetrum.Connectors.Jira.Tests;

public sealed class JiraClientTests : IDisposable
{
    private readonly FakeJira _jira = new();
    private readonly JiraOptions _options = new() { Url = new Uri("https://example.atlassian.net"), Email = "bot@example.com", ApiToken = "secret-token" };
    private readonly DestinationOptions _destination = new() { Key = "network", Name = "Network", Project = "NET", IssueType = "Bug", Labels = { "itsm" } };

    private JiraClient Client => new(_jira, Options.Create(_options), TimeProvider.System, NullLogger<JiraClient>.Instance);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _jira.Dispose();

    private Task<string> CreateAsync() => Client.CreateAsync(_destination, "VPN down", JiraDocument.Create("Help", "INC000001", new Uri("https://itsm.example.com/work-items/1")), "noetrum-1", Ct);

    private static string Issue(string id, string status, string category) =>
        $$"""{"id":"{{id}}","key":"NET-{{id}}","fields":{"status":{"name":"{{status}}","statusCategory":{"key":"{{category}}"} } } }""";

    [Fact]
    public async Task It_creates_an_issue_as_configured()
    {
        _jira.Answer(HttpStatusCode.Created, """{"id":"10001","key":"NET-1"}""");
        Assert.Equal("10001", await CreateAsync());

        var (request, authorization, body) = Assert.Single(_jira.Received);
        Assert.Equal("POST https://example.atlassian.net/rest/api/3/issue", request);
        Assert.Equal($"Basic {Convert.ToBase64String(Encoding.UTF8.GetBytes("bot@example.com:secret-token"))}", authorization);
        var fields = body!["fields"]!;
        Assert.Equal(("NET", "Bug", "VPN down"), ((string)fields["project"]!["key"]!, (string)fields["issuetype"]!["name"]!, (string)fields["summary"]!));
        Assert.Equal(["itsm", "noetrum-1"], fields["labels"]!.AsArray().Select(l => (string)l!));
    }

    [Fact]
    public async Task Scoped_tokens_use_the_api_address()
    {
        _options.ApiUrl = new Uri("https://api.atlassian.com/ex/jira/abc/");
        await Client.CheckSignInAsync(Ct);
        Assert.Equal("GET https://api.atlassian.com/ex/jira/abc/rest/api/3/myself", Assert.Single(_jira.Received).Request);
    }

    [Fact]
    public async Task A_refusal_has_jiras_own_words()
    {
        _jira.Answer(HttpStatusCode.BadRequest, """{"errorMessages":["No."],"errors":{"components":"Component/s is required."}}""");
        Assert.Equal("No. components: Component/s is required.", (await Assert.ThrowsAsync<JiraRefusedException>(CreateAsync)).Message);

        _jira.Answers.Enqueue(() => new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("<html>", Encoding.UTF8, "text/html") });
        Assert.Equal("Jira answered 400.", (await Assert.ThrowsAsync<JiraRefusedException>(CreateAsync)).Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Redirect)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Other_errors_are_tried_again_and_never_show_the_token(HttpStatusCode status)
    {
        _jira.Answer(status);
        var error = await Assert.ThrowsAsync<JiraUnavailableException>(CreateAsync);
        Assert.Contains(((int)status).ToString(System.Globalization.CultureInfo.InvariantCulture), error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-token", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task It_waits_as_long_as_jira_asks()
    {
        _jira.Answers.Enqueue(() =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(90));
            return response;
        });
        Assert.Equal(TimeSpan.FromSeconds(90), (await Assert.ThrowsAsync<JiraUnavailableException>(CreateAsync)).RetryAfter);
    }

    [Fact]
    public async Task Statuses_become_states_by_their_category()
    {
        _jira.Answer(HttpStatusCode.OK, $$"""{"issues":[{{Issue("1", "Backlog", "new")}},{{Issue("2", "In review", "indeterminate")}},{{Issue("3", "Shipped", "done")}},{{Issue("4", "Odd", "undefined")}}],"issueErrors":[{"id":"5","errorMessage":"Later"}]}""");
        var issues = await Client.GetIssuesAsync(["1", "2", "3", "4", "5", "6"], Ct);
        Assert.Equal(
            [("Backlog", EscalatedIssueState.ToDo), ("In review", EscalatedIssueState.InProgress), ("Shipped", EscalatedIssueState.Done), ("Odd", EscalatedIssueState.ToDo)],
            issues.Found.Values.OrderBy(i => i.Id, StringComparer.Ordinal).Select(i => (i.Status, i.State)));
        Assert.Equal(["5"], issues.Unknown);
    }

    [Fact]
    public async Task An_answer_without_issues_isnt_taken_for_missing_issues()
    {
        await Assert.ThrowsAsync<JiraUnavailableException>(() => Client.GetIssuesAsync(["1"], Ct));
        _jira.Answers.Enqueue(() => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>", Encoding.UTF8, "text/html") });
        await Assert.ThrowsAsync<JiraUnavailableException>(() => Client.GetIssuesAsync(["1"], Ct));
    }

    [Fact]
    public async Task It_finds_an_issue_by_label()
    {
        _jira.Answer(HttpStatusCode.OK, $$"""{"issues":[{{Issue("7", "Backlog", "new")}}]}""");
        Assert.Equal("NET-7", (await Client.FindByLabelAsync("noetrum-1", Ct))!.Key);
        Assert.Equal("labels = \"noetrum-1\" ORDER BY created ASC", (string)_jira.Received[0].Body!["jql"]!);

        _jira.Answer(HttpStatusCode.OK, """{"issues":[]}""");
        Assert.Null(await Client.FindByLabelAsync("noetrum-2", Ct));
    }
}
