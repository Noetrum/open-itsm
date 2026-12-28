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

    /// <summary>
    /// The alert opened its hourly limit of incidents already, so this episode was noted on its latest incident
    /// (<see cref="AlertResult.WorkItemId"/>) instead of opening another. Repeats of the episode change nothing.
    /// </summary>
    Flapping = 6,
}

/// <param name="WorkItemId">The alert's work item, when there is one.</param>
public sealed record AlertResult(string DedupKey, AlertOutcome Outcome, Guid? WorkItemId, string? Error = null);

public sealed record AlertIngestResult(IReadOnlyList<AlertResult> Alerts);

public sealed partial class WorkItemService
{
    /// <summary>The channel alerts are recorded under (a value of the channel list).</summary>
    public const string AlertChannel = "monitoring";

    /// <summary>Alert dedup keys are stored as external ids with this prefix (see <see cref="AlertFormats.ExternalId"/>).</summary>
    public const string AlertExternalIdPrefix = "alert:";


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
            // Each alert starts clean: a rejected change (validation runs after the entity is modified) must never be
            // saved by the next alert's SaveChanges.
            db.ChangeTracker.Clear();
            AlertResult result;
            try
            {
                result = alert.Action == AlertAction.Trigger
                    ? await TriggerAsync(source, typeKey, alert, cancellationToken)
                    : await ResolveAlertAsync(source, alert, resolutionCode, cancellationToken);
            }
            catch (DbUpdateException ex)
            {
                // One alert the database refuses (a concurrent edit, say) mustn't fail the rest, nor make the sender retry
                // alerts already applied.
                db.ChangeTracker.Clear();
                LogAlertSaveFailed(logger, source, alert.DedupKey, ex);
                result = new AlertResult(alert.DedupKey, AlertOutcome.Failed, null, "The work item couldn't be saved; try again later.");
            }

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
            return await IsIncidentAsync(existing, cancellationToken)
                ? new AlertResult(alert.DedupKey, AlertOutcome.Existing, existing)
                : new AlertResult(alert.DedupKey, AlertOutcome.Failed, null, "This dedup key is linked to something other than an incident.");
        }

        // A suppressed episode of a flapping alert was noted already; its repeats change nothing.
        if (await db.AlertEpisodes.AsNoTracking().Where(e => e.Source == source && e.ExternalId == externalId).Select(e => new { e.WorkItemId, e.Suppressed }).SingleOrDefaultAsync(cancellationToken)
            is { Suppressed: true } noted)
        {
            return new AlertResult(alert.DedupKey, AlertOutcome.Flapping, noted.WorkItemId);
        }

        var alertKey = AlertFormats.ExternalId(alert.Identity);
        var now = timeProvider.GetUtcNow();
        if (await FlappingIncidentAsync(source, alertKey, now, cancellationToken) is { } latest)
        {
            return await NoteFlappingAsync(source, alertKey, externalId, latest, alert, now, cancellationToken);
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
            if (created.Value is not { } item)
            {
                return new AlertResult(alert.DedupKey, AlertOutcome.Failed, null, Describe(created.Error));
            }

            db.AlertEpisodes.Add(new AlertEpisode(OrderedIds.Next(now), source, alertKey, externalId, item.Item.Id, suppressed: false, now));
            await db.SaveChangesAsync(cancellationToken);
            return new AlertResult(alert.DedupKey, AlertOutcome.Created, item.Item.Id);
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

        if (item.CoreTypeKey != "incident")
        {
            return new AlertResult(alert.DedupKey, AlertOutcome.Failed, null, "This dedup key is linked to something other than an incident.");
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

        // Incidents need a resolution code to resolve. The sender may name one, else "alert cleared" is used while
        // that value is active; a code a person already chose is kept.
        var patch = new JsonObject { ["status"] = target.Key };
        if (string.IsNullOrEmpty(item.ResolutionCode)
            && (!string.IsNullOrWhiteSpace(resolutionCode) ? resolutionCode.Trim() : await DefaultResolutionCodeAsync(cancellationToken)) is { } code)
        {
            patch["resolutionCode"] = code;
        }

        var updated = await UpdateCoreAsync(item, patch, item.Version, actor, cause: null, cancellationToken);
        return updated.Value is not null
            ? new AlertResult(alert.DedupKey, AlertOutcome.Resolved, id)
            : new AlertResult(alert.DedupKey, AlertOutcome.Failed, id, Describe(updated.Error));
    }

    private async Task<string?> DefaultResolutionCodeAsync(CancellationToken cancellationToken)
    {
        var values = await valueLists.GetValuesAsync(CoreTypeFields.Lists.IncidentResolution, cancellationToken);
        return values?.Any(v => v.Key == ResolutionCodes.AlertCleared && v.IsActive) == true ? ResolutionCodes.AlertCleared : null;
    }

    /// <summary>The alert's latest incident when it already opened its hourly limit of them, else null.</summary>
    private async Task<Guid?> FlappingIncidentAsync(string source, string alertKey, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var limit = await settings.GetAsync(ServiceDeskSettings.MaxAlertIncidentsPerHour, cancellationToken);
        if (limit == 0)
        {
            return null;
        }

        var opened = await db.AlertEpisodes.AsNoTracking()
            .Where(e => e.Source == source && e.AlertKey == alertKey && !e.Suppressed && e.OpenedAt > now.AddHours(-1))
            .OrderByDescending(e => e.OpenedAt)
            .Select(e => e.WorkItemId)
            .Take(limit)
            .ToListAsync(cancellationToken);
        return opened.Count >= limit ? opened[0] : null;
    }

    private async Task<AlertResult> NoteFlappingAsync(
        string source, string alertKey, string externalId, Guid incidentId, NormalizedAlert alert, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var actor = await GetActorAsync(cancellationToken);
        var item = await db.WorkItems.AsNoTracking().SingleOrDefaultAsync(w => w.Id == incidentId, cancellationToken);
        if (item is null || actor.PersonId is not { } me || !WorkItemAccess.Allows(actor, CorePermissions.WorkItemsUpdate, item))
        {
            return new AlertResult(alert.DedupKey, AlertOutcome.Failed, null, "The alert is flapping, and this integration may no longer change its latest incident.");
        }

        var limit = await settings.GetAsync(ServiceDeskSettings.MaxAlertIncidentsPerHour, cancellationToken);
        var body = Truncate($"The alert fired again (\"{alert.Title}\") after opening {limit} incidents within an hour, so no new incident was opened. It's flapping: check the monitor's thresholds.", Note.BodyMaxLength);
        db.AlertEpisodes.Add(new AlertEpisode(OrderedIds.Next(now), source, alertKey, externalId, incidentId, suppressed: true, now));
        await SaveNoteAsync(Note.ByPerson(OrderedIds.Next(now), incidentId, body, NoteVisibility.Internal, me, now), item.TypeKey, cause: null, cancellationToken);
        LogAlertFlapping(logger, source, alert.DedupKey, incidentId, limit);
        return new AlertResult(alert.DedupKey, AlertOutcome.Flapping, incidentId);
    }

    private async Task<bool> IsIncidentAsync(Guid id, CancellationToken cancellationToken) =>
        await db.WorkItems.AsNoTracking().AnyAsync(w => w.Id == id && w.CoreTypeKey == "incident", cancellationToken);

    /// <summary>Cuts long text with an ellipsis, never between the two halves of a surrogate pair (invalid UTF-16).</summary>
    internal static string Truncate(string text, int max)
    {
        if (text.Length <= max)
        {
            return text;
        }

        var cut = max - 1;
        if (char.IsHighSurrogate(text[cut - 1]))
        {
            cut--;
        }

        return text[..cut] + "…";
    }

    private static string Describe(WorkItemError? error) =>
        error is null ? "The work item couldn't be saved." : string.Join(" ", error.Errors.SelectMany(e => e.Value.Select(m => e.Key.Length == 0 ? m : $"{e.Key}: {m}")));

    [LoggerMessage(EventId = 4190, Level = LogLevel.Warning, Message = "Rejected a {Format} alert payload from integration {Source}: {Reason}")]
    private static partial void LogAlertRejected(ILogger logger, string source, string format, string reason);

    [LoggerMessage(EventId = 4194, Level = LogLevel.Warning, Message = "Alert {DedupKey} from integration {Source} couldn't be saved")]
    private static partial void LogAlertSaveFailed(ILogger logger, string source, string dedupKey, Exception exception);

    [LoggerMessage(EventId = 4191, Level = LogLevel.Information, Message = "Alert {DedupKey} from integration {Source}: {Outcome} (work item {WorkItemId})")]
    private static partial void LogAlertApplied(ILogger logger, string source, string dedupKey, AlertOutcome outcome, Guid? workItemId);

    [LoggerMessage(EventId = 4196, Level = LogLevel.Warning, Message = "Alert {DedupKey} from integration {Source} is flapping (over {Limit} incidents an hour); noted on work item {WorkItemId}")]
    private static partial void LogAlertFlapping(ILogger logger, string source, string dedupKey, Guid workItemId, int limit);

    [LoggerMessage(EventId = 4192, Level = LogLevel.Warning, Message = "Alert {DedupKey} from integration {Source} failed: {Error}")]
    private static partial void LogAlertFailed(ILogger logger, string source, string dedupKey, string? error);
}
