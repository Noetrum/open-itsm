using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.Cmdb.Domain;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.Cmdb.Application;

public sealed partial class DiscoveryService
{
    /// <summary>A Linux server with every development package has some 4,000.</summary>
    public const int MaxSoftware = 10_000;

    /// <summary>
    /// Replaces the list of what's installed on one of the caller's devices. A device has one list: whoever reports last is right about
    /// it, since lists from two tools at different times can't be combined into what's there now.
    /// </summary>
    public async Task<CmdbResult<ReportSoftwareResponse>> ReportSoftwareAsync(ReportSoftwareRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await SourceAsync(cancellationToken) is not { } source)
        {
            return IntegrationsOnly();
        }

        if (request.ExternalId is not { } externalId || !ConfigurationItem.IsValidExternalId(externalId))
        {
            return CmdbError.Invalid("externalId", "Say which device it is by the external id it was reported with.");
        }

        if (request.Software is not { Count: <= MaxSoftware } reported)
        {
            return CmdbError.Invalid("software", $"Send at most {MaxSoftware} entries.");
        }

        if ((await currentCaller.GetAsync(cancellationToken)).AgentDevice is { } own && externalId != own)
        {
            LogForeignDevice(logger, own, source);
            return CmdbError.Forbidden("An agent's key can report only the device it was issued for.");
        }

        var device = await db.ItemSources.AsNoTracking().Where(s => s.Source == source && s.ExternalId == externalId)
            .Join(db.Items, s => s.ItemId, i => i.Id, (s, i) => new { i.Id, i.TypeKey })
            .SingleOrDefaultAsync(cancellationToken);
        if (device is null || await HardwareFieldsAsync(device.TypeKey, cancellationToken) is null)
        {
            return CmdbError.NotFound;
        }

        var wanted = Usable(reported);
        var now = timeProvider.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Also locks the row, so two reports of one device wait for each other.
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO cmdb.software_inventories (item_id, source, reported_at) VALUES ({device.Id}, {source}, {now})
            ON CONFLICT (item_id) DO UPDATE SET source = excluded.source, reported_at = excluded.reported_at
            """,
            cancellationToken);
        var titles = await TitleIdsAsync(wanted, now, cancellationToken);
        var installed = wanted.Select(w => (TitleId: titles[(w.Name, w.Publisher)], w.Version)).ToHashSet();
        var before = await db.InstalledSoftware.Where(s => s.ItemId == device.Id).ToListAsync(cancellationToken);
        var known = before.Select(s => (s.TitleId, s.Version)).ToHashSet();

        var gone = before.Where(s => !installed.Contains((s.TitleId, s.Version))).ToList();
        db.InstalledSoftware.RemoveRange(gone);
        installed.ExceptWith(known);
        db.InstalledSoftware.AddRange(installed.Select(s => new InstalledSoftware(device.Id, s.TitleId, s.Version, now)));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        LogSoftware(logger, source, device.Id, wanted.Count, installed.Count, gone.Count);
        return new ReportSoftwareResponse(device.Id, wanted.Count, installed.Count, gone.Count);
    }

    private static HashSet<(string Name, string Publisher, string Version)> Usable(IReadOnlyList<DiscoveredSoftware> reported)
    {
        var usable = new HashSet<(string Name, string Publisher, string Version)>();
        foreach (var entry in reported)
        {
            if (DeviceFacts.Clean(entry?.Name, SoftwareTitle.NameMaxLength) is { } name)
            {
                usable.Add((name, DeviceFacts.Clean(entry!.Publisher, SoftwareTitle.PublisherMaxLength) ?? string.Empty,
                    DeviceFacts.Clean(entry.Version, InstalledSoftware.VersionMaxLength) ?? string.Empty));
            }
        }

        return usable;
    }

    /// <summary>The titles' ids, adding those no device had before.</summary>
    private async Task<Dictionary<(string Name, string Publisher), Guid>> TitleIdsAsync(
        IEnumerable<(string Name, string Publisher, string Version)> wanted, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // In one order for everyone, so that devices reporting the same new titles can't deadlock.
        var titles = wanted.Select(w => (w.Name, w.Publisher)).Distinct()
            .OrderBy(t => t.Name, StringComparer.Ordinal).ThenBy(t => t.Publisher, StringComparer.Ordinal).ToList();
        string[] names = [.. titles.Select(t => t.Name)];
        string[] publishers = [.. titles.Select(t => t.Publisher)];
        var found = await FindAsync();
        var missing = titles.Where(t => !found.ContainsKey(t)).ToList();
        if (missing.Count == 0)
        {
            return found;
        }

        Guid[] ids = [.. missing.Select(_ => OrderedIds.Next(now))];
        names = [.. missing.Select(t => t.Name)];
        publishers = [.. missing.Select(t => t.Publisher)];
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO cmdb.software_titles (id, name, publisher) SELECT * FROM unnest({ids}, {names}, {publishers})
            ON CONFLICT (name, publisher) DO NOTHING
            """,
            cancellationToken);
        foreach (var (title, id) in await FindAsync())
        {
            found[title] = id;
        }

        return found;

        async Task<Dictionary<(string Name, string Publisher), Guid>> FindAsync() =>
            await db.SoftwareTitles
                .FromSql($"SELECT t.* FROM cmdb.software_titles t JOIN unnest({names}, {publishers}) AS w (name, publisher) ON t.name = w.name AND t.publisher = w.publisher")
                .AsNoTracking()
                .ToDictionaryAsync(t => (t.Name, t.Publisher), t => t.Id, cancellationToken);
    }

    [LoggerMessage(EventId = 12056, Level = LogLevel.Information, Message = "{Source} reported {Count} programs on configuration item {ItemId}: {Added} new, {Removed} gone")]
    private static partial void LogSoftware(ILogger logger, string source, Guid itemId, int count, int added, int removed);
}
