using Microsoft.EntityFrameworkCore;
using Noetrum.Modules.Cmdb.Data;
using Noetrum.Modules.Cmdb.Domain;

namespace Noetrum.Modules.Cmdb.Application;

/// <summary>Which software is on which configuration items, as devices last reported it. Endpoints require <c>cmdb.read</c>.</summary>
public sealed class SoftwareService(CmdbDbContext db)
{
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 200;
    private const int SearchMaxLength = 200;
    private const int MaxVersions = 200;

    /// <summary>Installations that count: a retired item is only kept for its history.</summary>
    private IQueryable<InstalledSoftware> Current =>
        db.InstalledSoftware.AsNoTracking().Where(s => db.Items.Any(i => i.Id == s.ItemId && i.Status != CiStatus.Retired));

    public async Task<CmdbResult<ItemSoftwareDto>> ForItemAsync(Guid itemId, CancellationToken cancellationToken)
    {
        if (!await db.Items.AnyAsync(i => i.Id == itemId, cancellationToken))
        {
            return CmdbError.NotFound;
        }

        if (await db.SoftwareInventories.AsNoTracking().SingleOrDefaultAsync(i => i.ItemId == itemId, cancellationToken) is not { } inventory)
        {
            return new ItemSoftwareDto(null, null, []);
        }

        var items = await db.InstalledSoftware.AsNoTracking().Where(s => s.ItemId == itemId)
            .Join(db.SoftwareTitles, s => s.TitleId, t => t.Id, (s, t) => new { s, t })
            .OrderBy(x => x.t.SortName).ThenBy(x => x.t.Id).ThenBy(x => x.s.Version)
            .Select(x => new ItemSoftwareEntry(x.t.Id, x.t.Name, x.t.Publisher == "" ? null : x.t.Publisher, x.s.Version == "" ? null : x.s.Version, x.s.FirstSeenAt))
            .ToListAsync(cancellationToken);
        return new ItemSoftwareDto(inventory.ReportedAt, inventory.Source, items);
    }

    public async Task<CmdbResult<SoftwarePage>> ListAsync(string? q, Guid? after, int? limit, CancellationToken cancellationToken)
    {
        var text = q?.Trim();
        if (text is { Length: > SearchMaxLength } || (text is not null && text.Any(char.IsControl)))
        {
            return CmdbError.Invalid("q", $"Search text must be at most {SearchMaxLength} characters, without control characters.");
        }

        if (InvalidLimit(limit) is { } invalid)
        {
            return invalid;
        }

        var titles = db.SoftwareTitles.AsNoTracking().Where(t => Current.Any(s => s.TitleId == t.Id));
        if (!string.IsNullOrEmpty(text))
        {
            var pattern = $"%{text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal)}%";
            titles = titles.Where(t => EF.Functions.ILike(t.Name, pattern, "\\") || EF.Functions.ILike(t.Publisher, pattern, "\\"));
        }

        if (after is { } cursor)
        {
            // Also when that title is gone from the list by now.
            if (await db.SoftwareTitles.AsNoTracking().SingleOrDefaultAsync(t => t.Id == cursor, cancellationToken) is not { } last)
            {
                return CmdbError.Invalid("after", "Must be the next value of an earlier page.");
            }

            titles = titles.Where(t => t.SortName.CompareTo(last.SortName) > 0 || (t.SortName == last.SortName && t.Id > last.Id));
        }

        var take = limit ?? DefaultPageSize;
        var page = await titles.OrderBy(t => t.SortName).ThenBy(t => t.Id).Take(take + 1)
            .Select(t => new SoftwareSummary(t.Id, t.Name, t.Publisher == "" ? null : t.Publisher, Current.Where(s => s.TitleId == t.Id).Select(s => s.ItemId).Distinct().Count()))
            .ToListAsync(cancellationToken);
        return new SoftwarePage([.. page.Take(take)], page.Count > take ? page[take - 1].Id : null);
    }

    public async Task<CmdbResult<SoftwareDetail>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        if (await db.SoftwareTitles.AsNoTracking().SingleOrDefaultAsync(t => t.Id == id, cancellationToken) is not { } title)
        {
            return NotFound;
        }

        var installations = Current.Where(s => s.TitleId == id);
        var devices = await installations.Select(s => s.ItemId).Distinct().CountAsync(cancellationToken);
        var versions = await installations.GroupBy(s => s.Version)
            .Select(g => new { Version = g.Key, Devices = g.Count() })
            .OrderByDescending(v => v.Devices).ThenByDescending(v => v.Version).Take(MaxVersions)
            .ToListAsync(cancellationToken);
        return new SoftwareDetail(title.Id, title.Name, NullIfEmpty(title.Publisher), devices, [.. versions.Select(v => new SoftwareVersionCount(NullIfEmpty(v.Version), v.Devices))]);
    }

    /// <summary>The items that have a program, once per item: with several versions side by side, the highest in text order that matches.</summary>
    public async Task<CmdbResult<SoftwareDevicePage>> ListDevicesAsync(Guid id, string? version, Guid? after, int? limit, CancellationToken cancellationToken)
    {
        if (InvalidLimit(limit) is { } invalid)
        {
            return invalid;
        }

        if (version is not null && (version.Length > InstalledSoftware.VersionMaxLength || version.Any(char.IsControl)))
        {
            return CmdbError.Invalid("version", $"Must be at most {InstalledSoftware.VersionMaxLength} characters, without control characters.");
        }

        if (!await db.SoftwareTitles.AnyAsync(t => t.Id == id, cancellationToken))
        {
            return NotFound;
        }

        var installations = db.InstalledSoftware.AsNoTracking().Where(s => s.TitleId == id && (version == null || s.Version == version));
        var take = limit ?? DefaultPageSize;
        var page = await db.Items.AsNoTracking()
            .Where(i => i.Status != CiStatus.Retired && (after == null || i.Id > after) && installations.Any(s => s.ItemId == i.Id))
            .OrderBy(i => i.Id).Take(take + 1)
            .Select(i => new { i.Id, i.Name, i.TypeKey, i.Status, Installed = installations.Where(s => s.ItemId == i.Id).OrderByDescending(s => s.Version).First() })
            .Select(x => new SoftwareDevice(x.Id, x.Name, x.TypeKey, x.Status, x.Installed.Version == "" ? null : x.Installed.Version, x.Installed.FirstSeenAt))
            .ToListAsync(cancellationToken);
        return new SoftwareDevicePage([.. page.Take(take)], page.Count > take ? page[take - 1].ItemId : null);
    }

    private static CmdbError NotFound => CmdbError.Of(CmdbErrorKind.NotFound, "Software not found.");

    private static CmdbError? InvalidLimit(int? limit) =>
        limit is < 1 or > MaxPageSize ? CmdbError.Invalid("limit", $"Limit must be between 1 and {MaxPageSize}.") : null;

    private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;
}
