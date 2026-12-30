using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Kiota.Abstractions;
using Noetrum.Client;
using Noetrum.Client.Models;
using Noetrum.Connectors.Core;
using Noetrum.Connectors.Graph;

namespace Noetrum.Connectors.Entra;

/// <summary>One run: reads the directory, compares it with who was synced before, and sends the result to Noetrum.</summary>
internal sealed partial class DirectorySync(
    GraphDirectoryClient graph, NoetrumClient noetrum, IOptions<EntraOptions> entra, IOptions<SyncOptions> sync, ILogger<DirectorySync> logger)
    : IConnectorSync
{
    Task IConnectorSync.RunAsync(CancellationToken cancellationToken) => RunAsync(cancellationToken);

    /// <summary>Entra's immutable user id. Noetrum must identify sign-ins by it (<c>Security:SubjectClaimType</c>) and refuses the sync otherwise.</summary>
    public const string SubjectClaim = "oid";

    /// <summary>Deactivations always allowed, so the percentage doesn't stop a small team from removing anyone.</summary>
    public const int AlwaysAllowedDeactivations = 5;

    private const int BatchSize = 100;
    private const int PageSize = 1000;

    public async Task<SyncSummary> RunAsync(CancellationToken cancellationToken)
    {
        var settings = entra.Value;
        var users = await graph.GetUsersAsync(cancellationToken);
        var group = string.IsNullOrEmpty(settings.GroupId) ? null : await graph.GetGroupMemberIdsAsync(settings.GroupId, cancellationToken)
            ?? throw new InvalidOperationException("The group in Entra:GroupId doesn't exist, so nobody was synced.");
        var synced = await GetSyncedAsync(settings.Issuer, cancellationToken);

        var plan = SyncPlan.Create(users, group, settings.IncludeGuests, synced);
        foreach (var id in plan.BrokenLoops)
        {
            LogLoop(logger, id);
        }

        var allowed = Math.Max(AlwaysAllowedDeactivations, synced.Count * sync.Value.MaxDeactivationPercent / 100);
        var refused = plan.Deactivations > allowed;
        if (refused)
        {
            LogTooMany(logger, plan.Deactivations, synced.Count, allowed);
        }

        var counts = new Dictionary<DirectorySyncOutcome, int>();
        foreach (var batch in plan.Active.Chunk(BatchSize).Concat(refused ? [] : plan.Inactive.Chunk(BatchSize)))
        {
            var response = await noetrum.Api.V1.People.Directory.PostAsync(
                new DirectorySyncRequest { Issuer = settings.Issuer, SubjectClaim = SubjectClaim, People = [.. batch] }, cancellationToken: cancellationToken);
            foreach (var result in response?.People ?? [])
            {
                var outcome = result.Outcome ?? DirectorySyncOutcome.Failed;
                counts[outcome] = counts.GetValueOrDefault(outcome) + 1;
                if (outcome == DirectorySyncOutcome.Failed)
                {
                    var reasons = string.Join(" ", result.FieldErrors.Values.SelectMany(m => m));
                    LogFailed(logger, result.Subject, reasons);
                }
            }
        }

        var summary = new SyncSummary(
            counts.GetValueOrDefault(DirectorySyncOutcome.Created), counts.GetValueOrDefault(DirectorySyncOutcome.Updated),
            counts.GetValueOrDefault(DirectorySyncOutcome.Unchanged), counts.GetValueOrDefault(DirectorySyncOutcome.Failed), refused);
        LogDone(logger, summary);

        // After people, so new ones can be members straight away.
        if (sync.Value.Groups)
        {
            await SyncGroupsAsync(settings.Issuer, cancellationToken);
        }

        return summary;
    }

    private async Task SyncGroupsAsync(string issuer, CancellationToken cancellationToken)
    {
        var groups = await noetrum.Api.V1.Groups.GetAsync(cancellationToken: cancellationToken) ?? [];
        foreach (var group in groups.Where(g => !string.IsNullOrEmpty(g.ExternalId)))
        {
            if (!Guid.TryParse(group.ExternalId, out var entraId))
            {
                LogNotEntra(logger, group.Key);
                continue;
            }

            // A deleted group has no members, so what it gave access to ends too.
            var members = await graph.GetGroupMemberIdsAsync(entraId.ToString("D"), cancellationToken);
            if (members is null)
            {
                LogGroupMissing(logger, group.Key, entraId);
            }

            try
            {
                var result = await noetrum.Api.V1.Groups[group.Id!.Value].DirectoryMembers.PutAsync(
                    new DirectoryMembersRequest { Issuer = issuer, SubjectClaim = SubjectClaim, Subjects = [.. members ?? new HashSet<string>()] },
                    cancellationToken: cancellationToken);
                LogGroupDone(logger, group.Key, result?.Added, result?.Removed, result?.Unknown);
            }
            catch (ApiException ex) when (ex.ResponseStatusCode is 400 or 404 or 409)
            {
                // Something about this one group; the others can still be synced.
                LogGroupFailed(logger, group.Key, ex);
            }
        }
    }

    /// <summary>Subjects of the active people this connector synced earlier.</summary>
    private async Task<List<string>> GetSyncedAsync(string issuer, CancellationToken cancellationToken)
    {
        var subjects = new List<string>();
        Guid? after = null;
        do
        {
            var page = await noetrum.Api.V1.People.Directory.GetAsync(
                r => (r.QueryParameters.After, r.QueryParameters.Limit) = (after, PageSize), cancellationToken);
            subjects.AddRange((page?.People ?? []).Where(p => p.IsActive == true && p.Issuer == issuer).Select(p => p.Subject!));
            after = page?.Next;
        }
        while (after is not null);
        return subjects;
    }

    [LoggerMessage(EventId = 110, Level = LogLevel.Information, Message = "Sync finished: {Summary}")]
    private static partial void LogDone(ILogger logger, SyncSummary summary);

    [LoggerMessage(EventId = 111, Level = LogLevel.Error, Message = "Nobody was deactivated: this run would deactivate {Count} of {Synced} synced people, more than the {Allowed} allowed. If that's right, raise Sync:MaxDeactivationPercent for one run")]
    private static partial void LogTooMany(ILogger logger, int count, int synced, int allowed);

    [LoggerMessage(EventId = 112, Level = LogLevel.Warning, Message = "Noetrum refused {Subject}: {Reasons}")]
    private static partial void LogFailed(ILogger logger, string? subject, string reasons);

    [LoggerMessage(EventId = 113, Level = LogLevel.Warning, Message = "Managers form a loop in Entra; synced {Subject} without a manager")]
    private static partial void LogLoop(ILogger logger, string subject);

    [LoggerMessage(EventId = 114, Level = LogLevel.Information, Message = "Group {Group}: {Added} added, {Removed} removed, {Unknown} not in Noetrum")]
    private static partial void LogGroupDone(ILogger logger, string? group, int? added, int? removed, int? unknown);

    [LoggerMessage(EventId = 115, Level = LogLevel.Warning, Message = "Group {Group} is linked to {EntraGroup}, which doesn't exist in Entra; its synced members are removed")]
    private static partial void LogGroupMissing(ILogger logger, string? group, Guid entraGroup);

    [LoggerMessage(EventId = 116, Level = LogLevel.Warning, Message = "Skipped group {Group}: the id it's linked to isn't an Entra object id")]
    private static partial void LogNotEntra(ILogger logger, string? group);

    [LoggerMessage(EventId = 117, Level = LogLevel.Warning, Message = "Noetrum refused the members of group {Group}")]
    private static partial void LogGroupFailed(ILogger logger, string? group, Exception exception);
}

/// <param name="DeactivationsRefused">Too many people would have been deactivated, so none were.</param>
internal sealed record SyncSummary(int Created, int Updated, int Unchanged, int Failed, bool DeactivationsRefused);
