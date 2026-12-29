using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using EscalatedIssueState = Noetrum.Client.Models.EscalatedIssueState;

namespace Noetrum.Connectors.Jira;

/// <summary>Jira can't be used now, or not with these settings; try again later.</summary>
internal sealed class JiraUnavailableException(string message, TimeSpan? retryAfter = null, Exception? inner = null) : Exception(message, inner)
{
    public TimeSpan? RetryAfter { get; } = retryAfter;
}

/// <summary>Jira won't make this issue, however often it's asked. The message is Jira's own.</summary>
internal sealed class JiraRefusedException(string message) : Exception(message);

/// <param name="Id">Lasting; <paramref name="Key"/> changes when an issue moves to another project.</param>
internal sealed record JiraIssue(string Id, string Key, string Status, EscalatedIssueState State);

/// <param name="Found">By id.</param>
/// <param name="Unknown">Ids Jira couldn't look up just now, which says nothing about the issues.</param>
internal sealed record JiraIssues(IReadOnlyDictionary<string, JiraIssue> Found, IReadOnlySet<string> Unknown);

/// <summary>The few Jira Cloud calls the connector needs (REST API version 3).</summary>
internal sealed partial class JiraClient(IHttpClientFactory httpClientFactory, IOptions<JiraOptions> options, TimeProvider timeProvider, ILogger<JiraClient> logger)
{
    public const string HttpClientName = "Jira";

    /// <summary>The most Jira looks up in one call.</summary>
    public const int MaxIssuesPerRequest = 100;

    private const int StatusMaxLength = 100;

    /// <summary>
    /// Fails unless Jira knows the account. Without this, an expired token would go unnoticed: Jira treats some requests
    /// with a bad token as anonymous, and answers that there are no such issues.
    /// </summary>
    public async Task CheckSignInAsync(CancellationToken cancellationToken) =>
        await SendAsync(HttpMethod.Get, "myself", null, cancellationToken);

    /// <summary>The issue with <paramref name="label"/>, if there is one. Jira's search can be some seconds behind.</summary>
    public async Task<JiraIssue?> FindByLabelAsync(string label, CancellationToken cancellationToken)
    {
        var body = new JsonObject { ["jql"] = $"labels = \"{label}\" ORDER BY created ASC", ["fields"] = new JsonArray("status"), ["maxResults"] = 1 };
        var result = await SendAsync(HttpMethod.Post, "search/jql", body, cancellationToken);
        return result["issues"] is JsonArray { Count: > 0 } issues ? Read(issues[0]) : null;
    }

    /// <returns>The new issue's id.</returns>
    /// <exception cref="JiraRefusedException">The project, issue type or content isn't acceptable to Jira.</exception>
    public async Task<string> CreateAsync(DestinationOptions destination, string title, JsonObject description, string label, CancellationToken cancellationToken)
    {
        var body = new JsonObject
        {
            ["fields"] = new JsonObject
            {
                ["project"] = new JsonObject { ["key"] = destination.Project },
                ["issuetype"] = new JsonObject { ["name"] = destination.IssueType },
                ["summary"] = title,
                ["description"] = description,
                ["labels"] = new JsonArray([.. destination.Labels.Append(label).Distinct(StringComparer.Ordinal)]),
            },
        };
        var created = await SendAsync(HttpMethod.Post, "issue", body, cancellationToken, mayRefuse: true);
        var id = Text(created["id"]) ?? throw Unexpected();
        LogCreated(logger, id, destination.Key);
        return id;
    }

    /// <summary>Looks up issues by id. Ones that are in neither part of the answer are deleted, or hidden from the account.</summary>
    public async Task<JiraIssues> GetIssuesAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken)
    {
        var body = new JsonObject { ["issueIdsOrKeys"] = new JsonArray([.. ids]), ["fields"] = new JsonArray("status") };
        var result = await SendAsync(HttpMethod.Post, "issue/bulkfetch", body, cancellationToken);
        if (result["issues"] is not JsonArray issues)
        {
            throw Unexpected();
        }

        var unknown = (result["issueErrors"] as JsonArray ?? []).Select(e => Text(e?["id"])).OfType<string>().ToHashSet(StringComparer.Ordinal);
        return new JiraIssues(issues.Select(Read).ToDictionary(i => i.Id, StringComparer.Ordinal), unknown);
    }

    private static JiraIssue Read(JsonNode? issue)
    {
        var status = issue?["fields"]?["status"];
        if (Text(issue?["id"]) is not { } id || Text(issue?["key"]) is not { } key || Text(status?["name"]) is not { } name)
        {
            throw Unexpected();
        }

        // Every status belongs to one of Jira's fixed categories, whatever the project calls it.
        var state = Text(status?["statusCategory"]?["key"]) switch
        {
            "done" => EscalatedIssueState.Done,
            "indeterminate" => EscalatedIssueState.InProgress,
            _ => EscalatedIssueState.ToDo,
        };
        return new JiraIssue(id, key, name.Length > StatusMaxLength ? name[..StatusMaxLength] : name, state);
    }

    private async Task<JsonNode> SendAsync(HttpMethod method, string path, JsonObject? body, CancellationToken cancellationToken, bool mayRefuse = false)
    {
        var settings = options.Value;
        var root = (settings.ApiUrl ?? settings.Url!).AbsoluteUri.TrimEnd('/');
        using var request = new HttpRequestMessage(method, new Uri($"{root}/rest/api/3/{path}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{settings.Email}:{settings.ApiToken}")));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        try
        {
            using var response = await httpClientFactory.CreateClient(HttpClientName).SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                return await response.Content.ReadFromJsonAsync<JsonNode>(cancellationToken) ?? throw Unexpected();
            }

            if (mayRefuse && response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge or HttpStatusCode.UnprocessableEntity)
            {
                throw new JiraRefusedException(await ReadProblemAsync(response, cancellationToken) ?? $"Jira answered {(int)response.StatusCode}.");
            }

            var hint = response.StatusCode switch
            {
                HttpStatusCode.Unauthorized => " Check Jira:Email and Jira:ApiToken, and whether the token expired.",
                HttpStatusCode.Forbidden => " Check the account's access to Jira and the token's scopes.",
                HttpStatusCode.NotFound => " Check Jira:Url and Jira:ApiUrl.",
                _ => string.Empty,
            };
            var retryAfter = response.Headers.RetryAfter is { } header ? header.Delta ?? header.Date - timeProvider.GetUtcNow() : null;
            throw new JiraUnavailableException($"Jira answered {(int)response.StatusCode} to {path}.{hint}", retryAfter);
        }
        catch (HttpRequestException ex)
        {
            throw new JiraUnavailableException($"Jira couldn't be reached ({ex.HttpRequestError}).", inner: ex);
        }
        catch (JsonException ex)
        {
            throw new JiraUnavailableException("Jira's answer wasn't JSON. Check Jira:Url and Jira:ApiUrl.", inner: ex);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new JiraUnavailableException("Jira didn't answer in time.", inner: ex);
        }
    }

    /// <summary>Jira's own words, such as "components: Component/s is required."</summary>
    private static async Task<string?> ReadProblemAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var problem = await response.Content.ReadFromJsonAsync<JsonNode>(cancellationToken);
            var messages = (problem?["errorMessages"] as JsonArray ?? []).Select(Text).OfType<string>();
            var fields = (problem?["errors"] as JsonObject ?? []).Select(e => $"{e.Key}: {Text(e.Value)}");
            var text = string.Join(' ', messages.Concat(fields));
            return text.Length > 0 ? text : null;
        }
        catch (JsonException)
        {
            // Not from Jira itself, such as a proxy's error page; the status code has to do.
            return null;
        }
    }

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) && text.Length > 0 ? text : null;

    private static JiraUnavailableException Unexpected() => new("Jira's answer wasn't what its API describes.");

    [LoggerMessage(EventId = 500, Level = LogLevel.Information, Message = "Created issue {IssueId} for destination {Destination}")]
    private static partial void LogCreated(ILogger logger, string issueId, string destination);
}
