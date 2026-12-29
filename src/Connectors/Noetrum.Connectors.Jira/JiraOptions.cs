using System.Text.RegularExpressions;

namespace Noetrum.Connectors.Jira;

internal sealed class JiraOptions
{
    public const string SectionName = "Jira";

    /// <summary>The address people open Jira at, such as <c>https://example.atlassian.net</c>.</summary>
    public Uri? Url { get; set; }

    /// <summary>
    /// Where the API is, when that isn't <see cref="Url"/>: tokens with scopes, and those of service accounts, only work at
    /// <c>https://api.atlassian.com/ex/jira/{cloud id}</c>.
    /// </summary>
    public Uri? ApiUrl { get; set; }

    /// <summary>The account the token belongs to.</summary>
    public string Email { get; set; } = string.Empty;

    /// <summary>A secret. Never logged.</summary>
    public string ApiToken { get; set; } = string.Empty;

    /// <summary>How often to look for tickets to send.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>How often to look for issues whose status changed.</summary>
    public TimeSpan StatusInterval { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>The address people open Noetrum at, for links; <c>Noetrum:Url</c> when not set.</summary>
    public Uri? WebUrl { get; set; }

    public IList<DestinationOptions> Destinations { get; } = [];

    internal string? FindError()
    {
        if (!IsHttps(Url))
        {
            return "Jira:Url must be the https address of your Jira site.";
        }

        if (ApiUrl is not null && !IsHttps(ApiUrl))
        {
            return "Jira:ApiUrl must be an https address.";
        }

        if (string.IsNullOrWhiteSpace(Email) || Email.Contains(':', StringComparison.Ordinal) || string.IsNullOrWhiteSpace(ApiToken))
        {
            return "Jira:Email and Jira:ApiToken are required.";
        }

        if (PollInterval < TimeSpan.FromSeconds(10) || PollInterval > TimeSpan.FromMinutes(10))
        {
            return "Jira:PollInterval must be between 10 seconds and 10 minutes.";
        }

        if (StatusInterval < TimeSpan.FromMinutes(1) || StatusInterval > TimeSpan.FromDays(1))
        {
            return "Jira:StatusInterval must be between 1 minute and 1 day.";
        }

        if (WebUrl is { } web && !(web.IsAbsoluteUri && (web.Scheme == Uri.UriSchemeHttps || web.Scheme == Uri.UriSchemeHttp)))
        {
            return "Jira:WebUrl must be a web address.";
        }

        if (Destinations.Count is 0 or > 50)
        {
            return "Add 1 to 50 destinations, starting with Jira:Destinations:0:Key.";
        }

        if (Destinations.GroupBy(d => d.Key, StringComparer.Ordinal).Any(g => g.Count() > 1))
        {
            return "Each destination under Jira:Destinations needs its own Key.";
        }

        return Destinations.Select(d => d.FindError()).FirstOrDefault(e => e is not null);
    }

    private static bool IsHttps(Uri? url) => url is { IsAbsoluteUri: true } && url.Scheme == Uri.UriSchemeHttps;
}

/// <summary>A Jira project people can send tickets to, and what is made there.</summary>
internal sealed partial class DestinationOptions
{
    /// <summary>Identifies the destination to Noetrum. Keep it when renaming.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>What people choose from.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The project's key, such as <c>NET</c>.</summary>
    public string Project { get; set; } = string.Empty;

    /// <summary>The issue type's name in that project.</summary>
    public string IssueType { get; set; } = "Task";

    /// <summary>Labels added to every issue.</summary>
    public IList<string> Labels { get; } = [];

    internal string? FindError()
    {
        if (!KeyFormat().IsMatch(Key))
        {
            return "Every destination under Jira:Destinations needs a Key of 1-64 letters, digits, '.', '_' or '-'.";
        }

        if (string.IsNullOrWhiteSpace(Name) || Name.Length > 100)
        {
            return $"Destination '{Key}' needs a Name of at most 100 characters.";
        }

        if (string.IsNullOrWhiteSpace(Project) || string.IsNullOrWhiteSpace(IssueType))
        {
            return $"Destination '{Key}' needs a Project and an IssueType.";
        }

        return Labels.Any(l => string.IsNullOrEmpty(l) || l.Length > 255 || l.Any(char.IsWhiteSpace)) ? $"Destination '{Key}': Jira labels can't contain spaces." : null;
    }

    [GeneratedRegex(@"\A[A-Za-z0-9._-]{1,64}\z")]
    private static partial Regex KeyFormat();
}
