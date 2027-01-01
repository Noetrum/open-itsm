using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.Cmdb.Data;
using Noetrum.Modules.Cmdb.Domain;
using Noetrum.Persistence;
using Noetrum.SharedKernel.Concurrency;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.Cmdb.Application;

/// <param name="Owned">Devices the purchases valid today are good for; null for any number.</param>
/// <param name="Used">Devices that have any of its programs, without retired ones.</param>
/// <param name="Shortfall">How many more are used than owned; 0 when there are enough.</param>
/// <param name="ExpiresOn">When the next purchase that's valid today ends.</param>
public sealed record LicenceSummary(Guid Id, string Name, long? Owned, int Used, long Shortfall, DateOnly? ExpiresOn, int Products);

/// <param name="Version">For If-Match.</param>
public sealed record LicenceDto(
    Guid Id, string Name, string? Notes, long? Owned, int Used, long Shortfall, DateOnly? ExpiresOn,
    IReadOnlyList<LicencePurchase> Purchases, IReadOnlyList<SoftwareSummary> Products, DateTimeOffset UpdatedAt, string Version);

/// <param name="Products">Ids of the software it covers, up to 100. Each can be covered by one licence.</param>
/// <param name="Purchases">Up to 50. Don't put licence keys in them.</param>
public sealed record SaveLicenceRequest(string Name, IReadOnlyList<Guid>? Products = null, IReadOnlyList<LicencePurchase>? Purchases = null, string? Notes = null);

/// <summary>Software licences compared with what devices reported. Reading requires <c>licences.read</c>, changes <c>licences.manage</c>.</summary>
public sealed partial class LicenceService(CmdbDbContext db, TimeProvider timeProvider, ILogger<LicenceService> logger)
{
    private static readonly CmdbError Missing = CmdbError.Of(CmdbErrorKind.NotFound, "Licence not found.");

    private DateOnly Today => DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);

    /// <summary>Installations that count: a retired item is only kept for its history.</summary>
    private IQueryable<InstalledSoftware> Current =>
        db.InstalledSoftware.AsNoTracking().Where(s => db.Items.Any(i => i.Id == s.ItemId && i.Status != CiStatus.Retired));

    public async Task<IReadOnlyList<LicenceSummary>> ListAsync(CancellationToken cancellationToken)
    {
        var licences = await db.Licences.AsNoTracking().OrderBy(l => l.Id).Take(SoftwareLicence.MaxLicences).ToListAsync(cancellationToken);
        var products = await db.LicensedProducts.AsNoTracking().GroupBy(p => p.LicenceId)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);
        var used = await CountDevices(db.LicensedProducts).ToDictionaryAsync(g => g.LicenceId, g => g.Devices, cancellationToken);
        var today = Today;
        return
        [
            .. licences.OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase).ThenBy(l => l.Id).Select(l =>
            {
                var (owned, devices) = (l.OwnedOn(today), used.GetValueOrDefault(l.Id));
                return new LicenceSummary(l.Id, l.Name, owned, devices, ShortfallOf(owned, devices), NextEnd(l, today), products.GetValueOrDefault(l.Id));
            }),
        ];
    }

    public async Task<CmdbResult<LicenceDto>> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Licences.AsNoTracking().SingleOrDefaultAsync(l => l.Id == id, cancellationToken) is { } licence
            ? await ToDtoAsync(licence, cancellationToken)
            : Missing;

    public async Task<CmdbResult<LicenceDto>> CreateAsync(SaveLicenceRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // Concurrent creates could pass this together and overshoot by a few; the limit only bounds the list.
        if (await db.Licences.CountAsync(cancellationToken) >= SoftwareLicence.MaxLicences)
        {
            return CmdbError.Conflict($"There can be at most {SoftwareLicence.MaxLicences} licences.");
        }

        var now = timeProvider.GetUtcNow();
        var licence = new SoftwareLicence(OrderedIds.Next(now), now);
        db.Licences.Add(licence);
        return await WriteAsync(licence, request, cancellationToken);
    }

    public async Task<CmdbResult<LicenceDto>> UpdateAsync(Guid id, SaveLicenceRequest request, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var found = await FindForWriteAsync(id, ifMatch, cancellationToken);
        return found.Value is { } licence ? await WriteAsync(licence, request, cancellationToken) : found.Error!;
    }

    public async Task<CmdbError?> DeleteAsync(Guid id, string? ifMatch, CancellationToken cancellationToken)
    {
        var found = await FindForWriteAsync(id, ifMatch, cancellationToken);
        if (found.Value is not { } licence)
        {
            return found.Error;
        }

        // Through the change tracker, so the audit log records what it covered.
        db.LicensedProducts.RemoveRange(await db.LicensedProducts.Where(p => p.LicenceId == id).ToListAsync(cancellationToken));
        db.Licences.Remove(licence);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return CmdbError.PreconditionFailed;
        }

        LogDeleted(logger, id);
        return null;
    }

    private async Task<CmdbResult<SoftwareLicence>> FindForWriteAsync(Guid id, string? ifMatch, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return CmdbError.PreconditionRequired;
        }

        if (await db.Licences.SingleOrDefaultAsync(l => l.Id == id, cancellationToken) is not { } licence)
        {
            return Missing;
        }

        return EntityTag.TryParse(ifMatch, out var expected) && expected == licence.Version ? licence : CmdbError.PreconditionFailed;
    }

    private async Task<CmdbResult<LicenceDto>> WriteAsync(SoftwareLicence licence, SaveLicenceRequest request, CancellationToken cancellationToken)
    {
        var errors = Check(request);
        var wanted = (request.Products ?? []).Distinct().ToList();
        if (wanted.Count > SoftwareLicence.MaxProducts)
        {
            Add(errors, "products", $"A licence can cover at most {SoftwareLicence.MaxProducts} programs.");
        }
        else if (await db.SoftwareTitles.CountAsync(t => wanted.Contains(t.Id), cancellationToken) != wanted.Count)
        {
            Add(errors, "products", "One of these programs doesn't exist.");
        }
        else if (await db.LicensedProducts.AsNoTracking().Where(p => wanted.Contains(p.TitleId) && p.LicenceId != licence.Id)
            .Join(db.SoftwareTitles, p => p.TitleId, t => t.Id, (_, t) => t.Name).FirstOrDefaultAsync(cancellationToken) is { } taken)
        {
            Add(errors, "products", $"{taken} is covered by another licence already. Add the purchase to that one.");
        }

        if (errors.Count > 0)
        {
            return CmdbError.Invalid(errors);
        }

        var now = timeProvider.GetUtcNow();
        var purchases = (request.Purchases ?? []).Select(p => p with { Reference = Trimmed(p.Reference) }).ToList();
        licence.Replace(request.Name.Trim(), Trimmed(request.Notes), purchases, now);

        var covered = await db.LicensedProducts.Where(p => p.LicenceId == licence.Id).ToListAsync(cancellationToken);
        db.LicensedProducts.RemoveRange(covered.Where(p => !wanted.Contains(p.TitleId)));
        db.LicensedProducts.AddRange(wanted.Except(covered.Select(p => p.TitleId)).Select(t => new LicensedProduct(OrderedIds.Next(now), licence.Id, t)));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return CmdbError.PreconditionFailed;
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            return CmdbError.Conflict("Another licence just started to cover one of these programs. Reload and try again.");
        }

        LogSaved(logger, licence.Id, wanted.Count, purchases.Count);
        return await ToDtoAsync(licence, cancellationToken);
    }

    private static Dictionary<string, List<string>> Check(SaveLicenceRequest request)
    {
        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > SoftwareLicence.NameMaxLength || request.Name.Any(char.IsControl))
        {
            Add(errors, "name", $"A name is required, of at most {SoftwareLicence.NameMaxLength} characters.");
        }

        if (request.Notes?.Trim().Length > SoftwareLicence.NotesMaxLength)
        {
            Add(errors, "notes", $"Use at most {SoftwareLicence.NotesMaxLength} characters.");
        }

        var purchases = request.Purchases ?? [];
        if (purchases.Count > SoftwareLicence.MaxPurchases)
        {
            Add(errors, "purchases", $"Record at most {SoftwareLicence.MaxPurchases} purchases. Combine old ones.");
            return errors;
        }

        foreach (var (purchase, i) in purchases.Select((p, i) => (p, i)))
        {
            if (purchase is null)
            {
                Add(errors, $"purchases[{i}]", "A purchase is required.");
                continue;
            }

            if (purchase.Quantity is < 1 or > LicencePurchase.MaxQuantity)
            {
                Add(errors, $"purchases[{i}].quantity", $"Use 1 to {LicencePurchase.MaxQuantity:N0}, or leave it out for any number.");
            }

            if (purchase.ExpiresOn < purchase.StartsOn)
            {
                Add(errors, $"purchases[{i}].expiresOn", "It can't end before it starts.");
            }

            if (purchase.Reference is { } reference && (reference.Trim().Length > LicencePurchase.ReferenceMaxLength || reference.Any(char.IsControl)))
            {
                Add(errors, $"purchases[{i}].reference", $"Use at most {LicencePurchase.ReferenceMaxLength} characters, on one line.");
            }
        }

        return errors;
    }

    private async Task<LicenceDto> ToDtoAsync(SoftwareLicence licence, CancellationToken cancellationToken)
    {
        var products = await db.LicensedProducts.AsNoTracking().Where(p => p.LicenceId == licence.Id)
            .Join(db.SoftwareTitles, p => p.TitleId, t => t.Id, (_, t) => t)
            .OrderBy(t => t.SortName).ThenBy(t => t.Id)
            .Select(t => new SoftwareSummary(t.Id, t.Name, t.Publisher == "" ? null : t.Publisher, Current.Where(s => s.TitleId == t.Id).Select(s => s.ItemId).Distinct().Count()))
            .ToListAsync(cancellationToken);
        var used = await CountDevices(db.LicensedProducts.Where(p => p.LicenceId == licence.Id)).Select(g => g.Devices).SingleOrDefaultAsync(cancellationToken);
        var today = Today;
        var owned = licence.OwnedOn(today);
        return new LicenceDto(
            licence.Id, licence.Name, licence.Notes, owned, used, ShortfallOf(owned, used), NextEnd(licence, today), licence.Purchases, products, licence.UpdatedAt, EntityTag.Format(licence.Version));
    }

    private sealed record DeviceCount(Guid LicenceId, int Devices);

    /// <summary>A device with several of a licence's programs counts once. Licences nobody uses are left out.</summary>
    private IQueryable<DeviceCount> CountDevices(IQueryable<LicensedProduct> products) =>
        products.Join(Current, p => p.TitleId, s => s.TitleId, (p, s) => new { p.LicenceId, s.ItemId })
            .Distinct()
            .GroupBy(x => x.LicenceId)
            .Select(g => new DeviceCount(g.Key, g.Count()));

    private static long ShortfallOf(long? owned, int used) => owned is { } number ? Math.Max(0, used - number) : 0;

    private static DateOnly? NextEnd(SoftwareLicence licence, DateOnly today) => licence.Purchases.Where(p => p.IsValidOn(today)).Min(p => p.ExpiresOn);

    private static string? Trimmed(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static void Add(Dictionary<string, List<string>> errors, string field, string message)
    {
        if (!errors.TryGetValue(field, out var messages))
        {
            errors[field] = messages = [];
        }

        messages.Add(message);
    }

    [LoggerMessage(EventId = 12070, Level = LogLevel.Information, Message = "Licence {LicenceId} saved, covering {Products} programs with {Purchases} purchases")]
    private static partial void LogSaved(ILogger logger, Guid licenceId, int products, int purchases);

    [LoggerMessage(EventId = 12071, Level = LogLevel.Information, Message = "Licence {LicenceId} deleted")]
    private static partial void LogDeleted(ILogger logger, Guid licenceId);
}
