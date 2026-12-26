using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.ServiceDesk.Application.Alerts;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.SharedKernel.Domain;
using Npgsql;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>What became of one alert.</summary>
/// <remarks>Extensible: clients should tolerate outcomes added later.</remarks>
public enum AlertOutcome
{
    /// <summary>A new work item was opened for the alert.</summary>
    Created = 0,

    /// <summary>The alert's work item already exists; repeats change nothing.</summary>
    Existing = 1,

    /// <summary>The alert's work item was moved to a resolved status.</summary>
    Resolved = 2,

    /// <summary>The work item was already resolved or closed.</summary>
    AlreadyResolved = 3,

    /// <summary>A resolve for an alert with no work item (it fired before ingestion was set up, or was never sent).</summary>
    Ignored = 4,

    /// <summary>The alert couldn't be applied; see the error.</summary>
    Failed = 5,
}

/// <param name="WorkItemId">The alert's work item, when there is one.</param>
public sealed record AlertResult(string DedupKey, AlertOutcome Outcome, Guid? WorkItemId, string? Error = null);

public sealed record AlertIngestResult(IReadOnlyList<AlertResult> Alerts);

public sealed partial class WorkItemService
{
    /// <summary>The channel alerts are recorded under (a value of the channel list).</summary>
    public const string AlertChannel = "monitoring";


    /// <summary>
    /// Opens and resolves work items from monitoring alerts sent by the calling integration. Each alert's dedup key is
    /// linked as one of the integration's external ids, so repeats find the same item and other integrations can't
    /// touch it. Problems with one alert are reported in its result rather than failing the whole request, so the
    /// sender doesn't retry alerts that were applied.
    /// </summary>
    /// <param name="resolutionCode">Set when an alert resolves an incident that has no resolution code yet.</param>
    public async Task<WorkItemResult<AlertIngestResult>> IngestAlertsAsync(string format, string typeKey, string? resolutionCode, JsonObject payload, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(payload);
        var (source, sourceError) = await ExternalSourceAsync("alert", cancellationToken);
        if (sourceError is not null || source is null)
        {
            return sourceError ?? WorkItemError.Forbidden("Only integrations can send alerts.");
        }

        var type = await FindWorkItemTypeAsync(typeKey, cancellationToken);
        if (type is null)
        {
            return TypeNotFound;
        }

        if (type.CoreTypeKey != "incident" || type.IsAbstract)
        {
            return WorkItemError.Invalid("type", "Alerts open incidents: use incident or a concrete type derived from it.");
        }

        IReadOnlyList<NormalizedAlert> alerts;
        try
        {
            alerts = AlertFormats.Parse(format, payload);
        }
        catch (AlertFormatException ex)
        {
            LogAlertRejected(logger, source, format, ex.Message);
            return WorkItemError.Invalid(ex.Path, ex.Message);
        }

        var results = new List<AlertResult>(alerts.Count);
        foreach (var alert in alerts)
        {
            var result = alert.Action == AlertAction.Trigger
                ? await TriggerAsync(source, typeKey, alert, cancellationToken)
                : await ResolveAlertAsync(source, alert, resolutionCode, cancellationToken);
            if (result.Outcome == AlertOutcome.Failed)
            {
                LogAlertFailed(logger, source, result.DedupKey, result.Error);
            }
            else
            {
                LogAlertApplied(logger, source, result.DedupKey, result.Outcome, result.WorkItemId);
            }

            results.Add(result);
        }

        return new AlertIngestResult(results);
    }

    private async Task<Guid?> LinkedAsync(string source, string externalId, CancellationToken cancellationToken) =>
        await db.ExternalRefs.AsNoTracking()
            .Where(r => r.Source == source && r.ExternalId == externalId)
            .Select(r => (Guid?)r.WorkItemId)
            .SingleOrDefaultAsync(cancellationToken);

    private async Task<AlertResult> TriggerAsync(string source, string typeKey, NormalizedAlert alert, CancellationToken cancellationToken)
    {
        var externalId = AlertFormats.ExternalId(alert.DedupKey);
        if (await LinkedAsync(source, externalId, cancellationToken) is { } existing)
        {
            return new AlertResult(alert.DedupKey, AlertOutcome.Existing, existing);
        }

        var request = new CreateWorkItemRequest(
            typeKey,
            Truncate(alert.Title, WorkItem.TitleMaxLength),
            alert.Description is null ? null : Truncate(alert.Description, WorkItem.DescriptionMaxLength),
            AlertFormats.Priority(alert.Severity),
            RequesterId: null,
            AssignmentGroupId: null,
            AssigneeId: null,
            Ext: null,
            Channel: AlertChannel);
        try
        {
            var created = await CreateAsync(request, new NewExternalRef(source, externalId), cancellationToken);
            return created.Value is { } item
                ? new AlertResult(alert.DedupKey, AlertOutcome.Created, item.Item.Id)
                : new AlertResult(alert.DedupKey, AlertOutcome.Failed, null, Describe(created.Error));
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // A concurrent delivery of the same alert opened it first.
            db.ChangeTracker.Clear();
            return new AlertResult(alert.DedupKey, AlertOutcome.Existing, await LinkedAsync(source, externalId, cancellationToken));
        }
    }

    private async Task<AlertResult> ResolveAlertAsync(string source, NormalizedAlert alert, string? resolutionCode, CancellationToken cancellationToken)
    {
        if (await LinkedAsync(source, AlertFormats.ExternalId(alert.DedupKey), cancellationToken) is not { } id)
        {
            return new AlertResult(alert.DedupKey, AlertOutcome.Ignored, null);
        }

        var actor = await GetActorAsync(cancellationToken);
        var item = await db.WorkItems.Where(WorkItemAccess.Filter(actor, CorePermissions.WorkItemsRead)).SingleOrDefaultAsync(w => w.Id == id, cancellationToken);
        if (item is null || !WorkItemAccess.Allows(actor, CorePermissions.WorkItemsUpdate, item))
        {
            return new AlertResult(alert.DedupKey, AlertOutcome.Failed, id, "This integration may no longer change the alert's work item.");
        }

        if (item.StateCategory is StateCategory.Resolved or StateCategory.Closed)
        {
            return new AlertResult(alert.DedupKey, AlertOutcome.AlreadyResolved, id);
        }

        // The first resolved status the lifecycle lets the item move to; lifecycles that need a person to resolve
        // (no such transition) leave the item for them.
        var lifecycle = await schemas.GetLifecycleAsync(item.TypeKey, cancellationToken);
        var target = lifecycle?.NextStatuses(item.Status)
            .Select(lifecycle.Find)
            .FirstOrDefault(s => s is { IsActive: true, Category: StateCategory.Resolved });
        if (target is null)
        {
            return new AlertResult(alert.DedupKey, AlertOutcome.Failed, id, $"The lifecycle has no resolved status to move to from '{item.Status}'.");
        }

        // Incidents need a resolution code to resolve. The sender may name one; a code a person already chose is kept.
        var patch = new JsonObject { ["status"] = target.Key };
        if (string.IsNullOrEmpty(item.ResolutionCode) && !string.IsNullOrWhiteSpace(resolutionCode))
        {
            patch["resolutionCode"] = resolutionCode.Trim();
        }

        var updated = await UpdateCoreAsync(item, patch, item.Version, actor, cause: null, cancellationToken);
        return updated.Value is not null
            ? new AlertResult(alert.DedupKey, AlertOutcome.Resolved, id)
            : new AlertResult(alert.DedupKey, AlertOutcome.Failed, id, Describe(updated.Error));
    }

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";

    private static string Describe(WorkItemError? error) =>
        error is null ? "The work item couldn't be saved." : string.Join(" ", error.Errors.SelectMany(e => e.Value.Select(m => e.Key.Length == 0 ? m : $"{e.Key}: {m}")));

    [LoggerMessage(EventId = 4190, Level = LogLevel.Warning, Message = "Rejected a {Format} alert payload from integration {Source}: {Reason}")]
    private static partial void LogAlertRejected(ILogger logger, string source, string format, string reason);

    [LoggerMessage(EventId = 4191, Level = LogLevel.Information, Message = "Alert {DedupKey} from integration {Source}: {Outcome} (work item {WorkItemId})")]
    private static partial void LogAlertApplied(ILogger logger, string source, string dedupKey, AlertOutcome outcome, Guid? workItemId);

    [LoggerMessage(EventId = 4192, Level = LogLevel.Warning, Message = "Alert {DedupKey} from integration {Source} failed: {Error}")]
    private static partial void LogAlertFailed(ILogger logger, string source, string dedupKey, string? error);
}
