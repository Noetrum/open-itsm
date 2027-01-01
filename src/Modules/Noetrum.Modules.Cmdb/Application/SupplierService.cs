using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.Cmdb.Data;
using Noetrum.Modules.Cmdb.Domain;
using Noetrum.Persistence;
using Noetrum.SharedKernel.Concurrency;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.Cmdb.Application;

/// <summary>The companies contracts and orders are with. Reading requires <c>contracts.read</c>, changes <c>contracts.manage</c>.</summary>
public sealed partial class SupplierService(CmdbDbContext db, TimeProvider timeProvider, ILogger<SupplierService> logger)
{
    private static readonly CmdbError Missing = CmdbError.Of(CmdbErrorKind.NotFound, "Supplier not found.");

    public async Task<IReadOnlyList<SupplierDto>> ListAsync(CancellationToken cancellationToken)
    {
        var suppliers = await db.Suppliers.AsNoTracking().OrderBy(s => s.Id).Take(Supplier.MaxSuppliers)
            .Select(s => new { Supplier = s, Agreements = db.Agreements.Count(a => a.SupplierId == s.Id) })
            .ToListAsync(cancellationToken);
        return [.. suppliers.OrderBy(s => s.Supplier.Name, StringComparer.OrdinalIgnoreCase).Select(s => ToDto(s.Supplier, s.Agreements))];
    }

    public async Task<CmdbResult<SupplierDto>> CreateAsync(SaveSupplierRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // Concurrent creates could pass this together and overshoot by a few; the limit only bounds the list.
        if (await db.Suppliers.CountAsync(cancellationToken) >= Supplier.MaxSuppliers)
        {
            return CmdbError.Conflict($"There can be at most {Supplier.MaxSuppliers} suppliers.");
        }

        var now = timeProvider.GetUtcNow();
        var supplier = new Supplier(OrderedIds.Next(now), now);
        db.Suppliers.Add(supplier);
        return await WriteAsync(supplier, request, cancellationToken);
    }

    public async Task<CmdbResult<SupplierDto>> UpdateAsync(Guid id, SaveSupplierRequest request, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var found = await FindForWriteAsync(id, ifMatch, cancellationToken);
        return found.Value is { } supplier ? await WriteAsync(supplier, request, cancellationToken) : found.Error!;
    }

    public async Task<CmdbError?> DeleteAsync(Guid id, string? ifMatch, CancellationToken cancellationToken)
    {
        var found = await FindForWriteAsync(id, ifMatch, cancellationToken);
        if (found.Value is not { } supplier)
        {
            return found.Error;
        }

        var inUse = CmdbError.Conflict("There are contracts or orders with this supplier. Delete those first, or keep the supplier.");
        if (await db.Agreements.AnyAsync(a => a.SupplierId == id, cancellationToken))
        {
            return inUse;
        }

        db.Suppliers.Remove(supplier);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return CmdbError.PreconditionFailed;
        }
        catch (DbUpdateException ex) when (ex.IsForeignKeyViolation())
        {
            return inUse;
        }

        LogDeleted(logger, id);
        return null;
    }

    private async Task<CmdbResult<Supplier>> FindForWriteAsync(Guid id, string? ifMatch, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return CmdbError.PreconditionRequired;
        }

        if (await db.Suppliers.SingleOrDefaultAsync(s => s.Id == id, cancellationToken) is not { } supplier)
        {
            return Missing;
        }

        return EntityTag.TryParse(ifMatch, out var expected) && expected == supplier.Version ? supplier : CmdbError.PreconditionFailed;
    }

    private async Task<CmdbResult<SupplierDto>> WriteAsync(Supplier supplier, SaveSupplierRequest request, CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > Supplier.NameMaxLength || request.Name.Any(char.IsControl))
        {
            errors["name"] = [$"A name is required, of at most {Supplier.NameMaxLength} characters."];
        }

        if (request.Contact?.Trim().Length > Supplier.ContactMaxLength)
        {
            errors["contact"] = [$"Use at most {Supplier.ContactMaxLength} characters."];
        }

        if (request.Notes?.Trim().Length > Supplier.NotesMaxLength)
        {
            errors["notes"] = [$"Use at most {Supplier.NotesMaxLength} characters."];
        }

        if (errors.Count > 0)
        {
            return CmdbError.Invalid(errors);
        }

        supplier.Replace(request.Name.Trim(), Trimmed(request.Contact), Trimmed(request.Notes), timeProvider.GetUtcNow());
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
            return CmdbError.Invalid("name", "There's already a supplier with this name.");
        }

        LogSaved(logger, supplier.Id);
        return ToDto(supplier, await db.Agreements.CountAsync(a => a.SupplierId == supplier.Id, cancellationToken));
    }

    private static SupplierDto ToDto(Supplier s, int agreements) => new(s.Id, s.Name, s.Contact, s.Notes, agreements, s.UpdatedAt, EntityTag.Format(s.Version));

    private static string? Trimmed(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    [LoggerMessage(EventId = 12085, Level = LogLevel.Information, Message = "Supplier {SupplierId} saved")]
    private static partial void LogSaved(ILogger logger, Guid supplierId);

    [LoggerMessage(EventId = 12086, Level = LogLevel.Information, Message = "Supplier {SupplierId} deleted")]
    private static partial void LogDeleted(ILogger logger, Guid supplierId);
}
