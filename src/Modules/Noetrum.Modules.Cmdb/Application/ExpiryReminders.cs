using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Modules.Cmdb.Contracts;
using Noetrum.Modules.Cmdb.Data;
using Noetrum.Modules.Cmdb.Domain;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.Settings.Contracts;

namespace Noetrum.Modules.Cmdb.Application;

/// <summary>
/// Reminds whoever looks after an item before its certificate, warranty or support runs out: its technical owner, or
/// else its support group. Everything due for the same person or group goes into one internal event, which the
/// Notifications module turns into one notification.
/// </summary>
public sealed partial class ExpiryReminderRunner(
    CmdbDbContext db, IDirectory directory, ISystemSettings settings, TimeProvider timeProvider, ILogger<ExpiryReminderRunner> logger)
{
    /// <summary>Dates named in one reminder; it says how many more there are.</summary>
    public const int MaxNamedDates = 20;

    private const string TechnicalOwner = "technical_owner";
    private const int LockSpace = 0x434d44;
    private const int LockKey = 1;

    private sealed record Due(Guid ItemId, string ItemName, string Field, CmdbReminderEvents.ExpiryKind What, DateOnly On, ExpiryStage Stage, Guid? OwnerId, Guid? GroupId);

    /// <summary>Sends the reminders that are due today (UTC). Returns how many people and groups were reminded.</summary>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var period = await settings.GetAsync(CmdbSettings.ExpiryReminderDays, cancellationToken);
        if (period == 0)
        {
            return 0;
        }

        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // One instance at a time: the records of what was sent and the reminders commit together, or not at all.
        if (!await db.Database.SqlQuery<bool>($"SELECT pg_try_advisory_xact_lock({LockSpace}, {LockKey}) AS \"Value\"").SingleAsync(cancellationToken))
        {
            LogBusy(logger);
            return 0;
        }

        var now = timeProvider.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var sent = new Dictionary<(Guid, string), ExpiryReminder>();
        var due = await FindDueAsync(today, period, sent, cancellationToken);
        var owners = due.Select(d => d.OwnerId).OfType<Guid>().ToHashSet();
        var people = await directory.GetPeopleAsync(owners, cancellationToken);

        var reminded = 0;
        foreach (var group in due.GroupBy(d => RecipientOf(d, people)))
        {
            var dates = group.OrderBy(d => d.On).ThenBy(d => d.ItemName, StringComparer.OrdinalIgnoreCase).ToList();
            var (personId, groupId) = group.Key;
            if (personId is null && groupId is null)
            {
                // Not recorded as sent, so whoever becomes responsible later is still told.
                LogNobody(logger, dates.Count);
                continue;
            }

            db.EnqueueEvent(CmdbReminderEvents.ItemsExpiring,
                new CmdbReminderEvents.ItemsExpiringPayload(personId, groupId, dates.Count,
                    [.. dates.Take(MaxNamedDates).Select(d => new CmdbReminderEvents.ExpiringDate(d.ItemId, d.ItemName, d.What, d.On, d.Stage == ExpiryStage.Passed))]),
                now);
            foreach (var date in dates)
            {
                if (!sent.TryGetValue((date.ItemId, date.Field), out var reminder))
                {
                    reminder = new ExpiryReminder(date.ItemId, date.Field);
                    db.ExpiryReminders.Add(reminder);
                }

                reminder.Sent(date.On, date.Stage, now);
            }

            reminded++;
            LogReminded(logger, personId, groupId, dates.Count);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        db.ChangeTracker.Clear();
        return reminded;
    }

    /// <summary>Dates whose reminder for today hasn't been sent. Fills <paramref name="sent"/> with the reminders already recorded for those items.</summary>
    private async Task<List<Due>> FindDueAsync(DateOnly today, int period, Dictionary<(Guid, string), ExpiryReminder> sent, CancellationToken cancellationToken)
    {
        // Not AsNoTracking: that would carry over to the reminders query below, whose rows are updated.
        var expiring = db.Items.Expiring(today, period);
        var items = await expiring.Select(i => new { i.Id, i.Name, i.OwnerGroupId, i.Ext }).ToListAsync(cancellationToken);
        var expiringIds = expiring.Select(i => i.Id);
        foreach (var reminder in await db.ExpiryReminders.Where(r => expiringIds.Contains(r.ItemId)).ToListAsync(cancellationToken))
        {
            sent[(reminder.ItemId, reminder.Field)] = reminder;
        }

        var due = new List<Due>();
        foreach (var item in items)
        {
            foreach (var (field, what) in CiExpiry.Fields)
            {
                if (CiExpiry.ReadDate(item.Ext, field) is { } on
                    && CiExpiry.StageOf(on, today, period) is { } stage
                    && !(sent.TryGetValue((item.Id, field), out var last) && last.Covers(on, stage)))
                {
                    due.Add(new Due(item.Id, item.Name, field, what, on, stage, ReadGuid(item.Ext[TechnicalOwner]), item.OwnerGroupId));
                }
            }
        }

        return due;
    }

    /// <summary>The technical owner while they're active, or else the support group.</summary>
    private static (Guid? PersonId, Guid? GroupId) RecipientOf(Due due, IReadOnlyDictionary<Guid, PersonInfo> people) =>
        due.OwnerId is { } owner && people.TryGetValue(owner, out var person) && person is { IsActive: true, Kind: PersonKind.Person }
            ? (owner, null)
            : (null, due.GroupId);

    private static Guid? ReadGuid(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) && Guid.TryParse(text, out var id) ? id : null;

    [LoggerMessage(EventId = 7400, Level = LogLevel.Information, Message = "Reminded person {PersonId} or group {GroupId} of {Count} expiry dates")]
    private static partial void LogReminded(ILogger logger, Guid? personId, Guid? groupId, int count);

    [LoggerMessage(EventId = 7401, Level = LogLevel.Information, Message = "{Count} expiry dates are due a reminder, but their items have no active technical owner or support group")]
    private static partial void LogNobody(ILogger logger, int count);

    [LoggerMessage(EventId = 7402, Level = LogLevel.Debug, Message = "Another instance is sending expiry reminders; skipped")]
    private static partial void LogBusy(ILogger logger);
}

/// <summary>Looks for expiry reminders that are due every hour (see <see cref="ExpiryReminderRunner"/>), so a missed day is caught up soon.</summary>
internal sealed partial class ExpiryReminderScheduler(
    IServiceScopeFactory scopeFactory, IOptions<CmdbOptions> options, TimeProvider timeProvider, ILogger<ExpiryReminderScheduler> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.RunExpiryReminders)
        {
            LogOff(logger);
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ExpiryReminderRunner>().RunAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // Top-level loop of a background service: log and keep polling (e.g. database briefly unavailable).
                LogFailed(logger, ex);
            }

            await Task.Delay(Interval, timeProvider, stoppingToken);
        }
    }

    [LoggerMessage(EventId = 7403, Level = LogLevel.Information, Message = "Expiry reminders are off in this process (Cmdb:RunExpiryReminders)")]
    private static partial void LogOff(ILogger logger);

    [LoggerMessage(EventId = 7404, Level = LogLevel.Error, Message = "Expiry reminders failed")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
