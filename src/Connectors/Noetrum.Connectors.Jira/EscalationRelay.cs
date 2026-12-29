using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Client;
using Noetrum.Client.Models;
using Noetrum.Connectors.Core;

namespace Noetrum.Connectors.Jira;

/// <summary>
/// Issues made but not yet reported to Noetrum, by escalation. Jira's search takes a moment to find a new issue, so this is
/// what prevents a second one when reporting the first fails.
/// </summary>
internal sealed class UnreportedIssues
{
    public ConcurrentDictionary<Guid, string> Ids { get; } = [];
}

/// <summary>Makes Jira issues for escalated tickets, and tells Noetrum how they are getting on.</summary>
internal sealed partial class EscalationRelay(
    NoetrumClient noetrum,
    JiraClient jira,
    UnreportedIssues unreported,
    IOptions<JiraOptions> jiraOptions,
    IOptions<NoetrumOptions> noetrumOptions,
    ILogger<EscalationRelay> logger)
{
    /// <summary>One ticket Jira chokes on mustn't hold up the rest, but when Jira is down there's no point in trying them all.</summary>
    private const int MaxFailuresInARow = 3;

    /// <summary>Finds the issue again when it's unclear whether it was made.</summary>
    public static string LabelFor(Guid escalationId) => $"noetrum-{escalationId:N}";

    /// <summary>Tells Noetrum where tickets can be sent.</summary>
    public async Task OfferAsync(CancellationToken cancellationToken)
    {
        var destinations = jiraOptions.Value.Destinations.Select(d => new OfferedDestination { Key = d.Key, Name = d.Name }).ToList();
        await noetrum.Api.V1.Escalations.Destinations.PutAsync(new OfferDestinationsRequest { Destinations = destinations }, cancellationToken: cancellationToken);
        LogOffered(logger, destinations.Count);
    }

    /// <returns>How many escalations were delivered or refused.</returns>
    /// <exception cref="JiraUnavailableException">Some couldn't be delivered now.</exception>
    public async Task<int> DeliverAsync(CancellationToken cancellationToken)
    {
        var pending = await noetrum.Api.V1.Escalations.Pending.GetAsync(cancellationToken: cancellationToken) ?? [];
        if (pending.Count == 0)
        {
            return 0;
        }

        await jira.CheckSignInAsync(cancellationToken);
        var (settled, failures) = (0, 0);
        JiraUnavailableException? problem = null;
        foreach (var escalation in pending)
        {
            try
            {
                settled += await DeliverAsync(escalation, cancellationToken) ? 1 : 0;
                failures = 0;
            }
            catch (JiraUnavailableException ex)
            {
                problem = ex;
                LogNotDelivered(logger, escalation.WorkItemNumber, ex.Message);
                if (++failures == MaxFailuresInARow || ex.RetryAfter is not null)
                {
                    break;
                }
            }
        }

        return problem is null ? settled : throw problem;
    }

    /// <returns>How many issues had changed.</returns>
    public async Task<int> RefreshAsync(CancellationToken cancellationToken)
    {
        var changed = 0;
        var signedIn = false;
        Guid? after = null;
        do
        {
            var page = await noetrum.Api.V1.Escalations.Tracked.GetAsync(request => request.QueryParameters.After = after, cancellationToken);
            if (page?.Items is not { Count: > 0 } tracked)
            {
                break;
            }

            if (!signedIn)
            {
                await jira.CheckSignInAsync(cancellationToken);
                signedIn = true;
            }

            foreach (var batch in tracked.Chunk(JiraClient.MaxIssuesPerRequest))
            {
                var issues = await jira.GetIssuesAsync([.. batch.Select(t => t.IssueId!).Distinct(StringComparer.Ordinal)], cancellationToken);
                foreach (var known in batch.Where(t => !issues.Unknown.Contains(t.IssueId!)))
                {
                    // An issue that's gone keeps its key and last status, so people can still ask about it.
                    var now = issues.Found.GetValueOrDefault(known.IssueId!) ?? new JiraIssue(known.IssueId!, known.IssueKey!, known.IssueStatus!, EscalatedIssueState.Missing);
                    if ((now.Key, now.Status, now.State) != (known.IssueKey, known.IssueStatus, known.IssueState))
                    {
                        await ReportAsync(known.Id!.Value, now, cancellationToken);
                        changed++;
                    }
                }
            }

            after = page.Next;
        }
        while (after is not null);

        return changed;
    }

    /// <returns>False when it has to be tried again.</returns>
    private async Task<bool> DeliverAsync(PendingEscalationDto escalation, CancellationToken cancellationToken)
    {
        var id = escalation.Id!.Value;
        if (jiraOptions.Value.Destinations.FirstOrDefault(d => d.Key == escalation.DestinationKey) is not { } destination)
        {
            // Offered by an earlier configuration, and not yet withdrawn.
            LogUnknownDestination(logger, escalation.WorkItemNumber, escalation.DestinationKey);
            return false;
        }

        JiraIssue issue;
        try
        {
            issue = await FindOrCreateAsync(escalation, destination, cancellationToken);
        }
        catch (JiraRefusedException ex)
        {
            LogRefused(logger, escalation.WorkItemNumber, destination.Key, ex.Message);
            await ReportFailureAsync(id, ex.Message, cancellationToken);
            return true;
        }

        await ReportAsync(id, issue, cancellationToken);
        unreported.Ids.TryRemove(id, out _);
        return true;
    }

    private async Task<JiraIssue> FindOrCreateAsync(PendingEscalationDto escalation, DestinationOptions destination, CancellationToken cancellationToken)
    {
        var id = escalation.Id!.Value;
        var label = LabelFor(id);
        if (!unreported.Ids.TryGetValue(id, out var issueId))
        {
            if (await jira.FindByLabelAsync(label, cancellationToken) is { } existing)
            {
                LogFound(logger, existing.Key, escalation.WorkItemNumber);
                return existing;
            }

            var web = (jiraOptions.Value.WebUrl ?? noetrumOptions.Value.Url!).AbsoluteUri.TrimEnd('/');
            var description = JiraDocument.Create(escalation.Description ?? string.Empty, escalation.WorkItemNumber!, new Uri($"{web}/work-items/{escalation.WorkItemId}"));
            issueId = await jira.CreateAsync(destination, escalation.Title!, description, label, cancellationToken);
            unreported.Ids[id] = issueId;
        }

        return (await jira.GetIssuesAsync([issueId], cancellationToken)).Found.GetValueOrDefault(issueId)
            ?? throw new JiraUnavailableException($"Issue {issueId} was created, but the account can't see it. Give it the Browse projects permission in {destination.Project}.");
    }

    private Task ReportAsync(Guid escalationId, JiraIssue issue, CancellationToken cancellationToken) =>
        noetrum.Api.V1.Escalations[escalationId].Issue.PutAsync(
            new ReportIssueRequest
            {
                IssueId = issue.Id,
                Key = issue.Key,
                Url = $"{jiraOptions.Value.Url!.AbsoluteUri.TrimEnd('/')}/browse/{Uri.EscapeDataString(issue.Key)}",
                Status = issue.Status,
                State = issue.State,
            },
            cancellationToken: cancellationToken);

    private async Task ReportFailureAsync(Guid escalationId, string problem, CancellationToken cancellationToken)
    {
        try
        {
            await noetrum.Api.V1.Escalations[escalationId].Failure.PostAsync(new ReportEscalationFailureRequest { Problem = problem }, cancellationToken: cancellationToken);
        }
        catch (ProblemDetails ex) when (ex.ResponseStatusCode == 409)
        {
            // Withdrawn in the meantime, so nobody is waiting for it.
            LogWithdrawn(logger, escalationId);
        }
    }

    [LoggerMessage(EventId = 510, Level = LogLevel.Information, Message = "Tickets can be sent to {Count} destinations")]
    private static partial void LogOffered(ILogger logger, int count);

    [LoggerMessage(EventId = 511, Level = LogLevel.Warning, Message = "{Number} wasn't sent and will be tried again: {Problem}")]
    private static partial void LogNotDelivered(ILogger logger, string? number, string problem);

    [LoggerMessage(EventId = 512, Level = LogLevel.Warning, Message = "Jira refused {Number} for {Destination}: {Problem}")]
    private static partial void LogRefused(ILogger logger, string? number, string destination, string problem);

    [LoggerMessage(EventId = 513, Level = LogLevel.Information, Message = "{IssueKey} was already made for {Number}")]
    private static partial void LogFound(ILogger logger, string issueKey, string? number);

    [LoggerMessage(EventId = 514, Level = LogLevel.Warning, Message = "{Number} is waiting for destination {Destination}, which isn't configured here")]
    private static partial void LogUnknownDestination(ILogger logger, string? number, string? destination);

    [LoggerMessage(EventId = 515, Level = LogLevel.Information, Message = "Escalation {EscalationId} was withdrawn before Jira refused it")]
    private static partial void LogWithdrawn(ILogger logger, Guid escalationId);
}
