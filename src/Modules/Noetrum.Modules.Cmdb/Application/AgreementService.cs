using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.Cmdb.Data;
using Noetrum.Modules.Cmdb.Domain;
using Noetrum.Persistence;
using Noetrum.SharedKernel.Concurrency;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.Cmdb.Application;

/// <summary>Contracts and orders, and the configuration items they're for. Reading requires <c>contracts.read</c>, changes <c>contracts.manage</c>.</summary>
public sealed partial class AgreementService(CmdbDbContext db, TimeProvider timeProvider, ILogger<AgreementService> logger)
{
    private const int ListLimit = 200;
    private const int SearchMaxLength = 200;
    private static readonly CmdbError Missing = CmdbError.Of(CmdbErrorKind.NotFound, "Contract or order not found.");

    /// <summary>Open ones first, and of those the ones that end soonest.</summary>
    public async Task<CmdbResult<AgreementList>> ListAsync(AgreementKind? kind, Guid? supplierId, string? q, CancellationToken cancellationToken)
    {
        var text = q?.Trim();
        if (text is { Length: > SearchMaxLength } || (text is not null && text.Any(char.IsControl)))
        {
            return CmdbError.Invalid("q", $"Search text must be at most {SearchMaxLength} characters, without control characters.");
        }

        if (kind is { } value && !Enum.IsDefined(value))
        {
            return CmdbError.Invalid("kind", $"Kind must be one of {string.Join(", ", Enum.GetNames<AgreementKind>())}.");
        }

        var found = db.Agreements.AsNoTracking().Where(a => (kind == null || a.Kind == kind) && (supplierId == null || a.SupplierId == supplierId));
        if (!string.IsNullOrEmpty(text))
        {
            var suppliers = db.Suppliers.WhereContainsIgnoringCase(db.Database, text, s => s.Name).Select(s => s.Id);
            var named = db.Agreements.WhereContainsIgnoringCase(db.Database, text, a => a.Name, a => a.Reference ?? "").Select(a => a.Id);
            found = found.Where(a => named.Contains(a.Id) || suppliers.Contains(a.SupplierId));
        }

        var page = await SummarizeAsync(
            found.OrderBy(a => a.Status == AgreementStatus.Open ? 0 : 1).ThenBy(a => a.EndsOn == null ? 1 : 0).ThenBy(a => a.EndsOn).ThenBy(a => a.Id).Take(ListLimit + 1), cancellationToken);
        return new AgreementList([.. page.Take(ListLimit)], page.Count > ListLimit);
    }

    /// <summary>The agreements for a configuration item. Null when it doesn't exist.</summary>
    public async Task<IReadOnlyList<AgreementSummary>?> OfItemAsync(Guid itemId, CancellationToken cancellationToken) =>
        await db.Items.AnyAsync(i => i.Id == itemId, cancellationToken)
            ? await SummarizeAsync(
                db.Agreements.AsNoTracking().Where(a => db.AgreementItems.Any(l => l.AgreementId == a.Id && l.ItemId == itemId))
                    .OrderBy(a => a.Status == AgreementStatus.Open ? 0 : 1).ThenByDescending(a => a.Id).Take(ListLimit),
                cancellationToken)
            : null;

    public async Task<CmdbResult<AgreementDto>> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Agreements.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id, cancellationToken) is { } agreement
            ? await ToDtoAsync(agreement, cancellationToken)
            : Missing;

    public async Task<CmdbResult<AgreementDto>> CreateAsync(SaveAgreementRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var now = timeProvider.GetUtcNow();
        var agreement = new Agreement(OrderedIds.Next(now), request.Kind, request.SupplierId, now);
        return await WriteAsync(agreement, isNew: true, request, cancellationToken);
    }

    public async Task<CmdbResult<AgreementDto>> UpdateAsync(Guid id, SaveAgreementRequest request, string? ifMatch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var found = await FindForWriteAsync(id, ifMatch, cancellationToken);
        return found.Value is { } agreement ? await WriteAsync(agreement, isNew: false, request, cancellationToken) : found.Error!;
    }

    public async Task<CmdbError?> DeleteAsync(Guid id, string? ifMatch, CancellationToken cancellationToken)
    {
        var found = await FindForWriteAsync(id, ifMatch, cancellationToken);
        if (found.Value is not { } agreement)
        {
            return found.Error;
        }

        // Through the change tracker, so the audit log records what it was for.
        db.AgreementItems.RemoveRange(await db.AgreementItems.Where(l => l.AgreementId == id).ToListAsync(cancellationToken));
        db.Agreements.Remove(agreement);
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

    private async Task<CmdbResult<Agreement>> FindForWriteAsync(Guid id, string? ifMatch, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return CmdbError.PreconditionRequired;
        }

        if (await db.Agreements.SingleOrDefaultAsync(a => a.Id == id, cancellationToken) is not { } agreement)
        {
            return Missing;
        }

        return EntityTag.TryParse(ifMatch, out var expected) && expected == agreement.Version ? agreement : CmdbError.PreconditionFailed;
    }

    private async Task<CmdbResult<AgreementDto>> WriteAsync(Agreement agreement, bool isNew, SaveAgreementRequest request, CancellationToken cancellationToken)
    {
        var errors = Check(request);
        if (!isNew && request.Kind != agreement.Kind)
        {
            Add(errors, "kind", "The kind can't change. Create another one instead.");
        }

        if (!await db.Suppliers.AnyAsync(s => s.Id == request.SupplierId, cancellationToken))
        {
            Add(errors, "supplierId", "Choose a supplier.");
        }

        var wanted = (request.Items ?? []).Distinct().ToList();
        if (wanted.Count > Agreement.MaxItems)
        {
            Add(errors, "items", $"It can be for at most {Agreement.MaxItems} configuration items.");
        }
        else if (await db.Items.CountAsync(i => wanted.Contains(i.Id), cancellationToken) != wanted.Count)
        {
            Add(errors, "items", "One of these configuration items doesn't exist.");
        }

        if (errors.Count > 0)
        {
            return CmdbError.Invalid(errors);
        }

        if (isNew)
        {
            db.Agreements.Add(agreement);
        }

        var now = timeProvider.GetUtcNow();
        agreement.Replace(
            request.SupplierId, request.Name.Trim(), Trimmed(request.Reference), request.Status, request.StartsOn, request.EndsOn, request.NoticeDays, request.Amount, Trimmed(request.Notes), now);

        var linked = await db.AgreementItems.Where(l => l.AgreementId == agreement.Id).ToListAsync(cancellationToken);
        db.AgreementItems.RemoveRange(linked.Where(l => !wanted.Contains(l.ItemId)));
        db.AgreementItems.AddRange(wanted.Except(linked.Select(l => l.ItemId)).Select(i => new AgreementItem(OrderedIds.Next(now), agreement.Id, i)));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return CmdbError.PreconditionFailed;
        }

        LogSaved(logger, agreement.Kind, agreement.Id, wanted.Count);
        return await ToDtoAsync(agreement, cancellationToken);
    }

    private static Dictionary<string, List<string>> Check(SaveAgreementRequest request)
    {
        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        if (!Enum.IsDefined(request.Kind))
        {
            Add(errors, "kind", $"Kind must be one of {string.Join(", ", Enum.GetNames<AgreementKind>())}.");
        }

        if (!Enum.IsDefined(request.Status))
        {
            Add(errors, "status", $"Status must be one of {string.Join(", ", Enum.GetNames<AgreementStatus>())}.");
        }

        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > Agreement.NameMaxLength || request.Name.Any(char.IsControl))
        {
            Add(errors, "name", $"A name is required, of at most {Agreement.NameMaxLength} characters.");
        }

        if (request.Reference is { } reference && (reference.Trim().Length > Agreement.ReferenceMaxLength || reference.Any(char.IsControl)))
        {
            Add(errors, "reference", $"Use at most {Agreement.ReferenceMaxLength} characters, on one line.");
        }

        if (request.EndsOn < request.StartsOn)
        {
            Add(errors, "endsOn", "It can't end before it starts.");
        }

        if (request.NoticeDays is { } notice)
        {
            if (request.Kind != AgreementKind.Contract || request.EndsOn is null)
            {
                Add(errors, "noticeDays", "Only a contract with an end has a notice period.");
            }
            else if (notice is < 0 or > Agreement.MaxNoticeDays)
            {
                Add(errors, "noticeDays", $"Use 0 to {Agreement.MaxNoticeDays} days.");
            }
        }

        if (request.Amount is { } amount)
        {
            if (amount.Value is < 0 or > AgreementAmount.Max || decimal.Round(amount.Value, 2) != amount.Value)
            {
                Add(errors, "amount.value", "Use an amount of zero or more, with at most two decimals.");
            }

            if (amount.Currency is not { Length: 3 } currency || !currency.All(char.IsAsciiLetterUpper))
            {
                Add(errors, "amount.currency", "Use a currency code of three capital letters, such as EUR.");
            }

            if (!Enum.IsDefined(amount.Per))
            {
                Add(errors, "amount.per", $"Use one of {string.Join(", ", Enum.GetNames<AmountPeriod>())}.");
            }
        }

        if (request.Notes?.Trim().Length > Agreement.NotesMaxLength)
        {
            Add(errors, "notes", $"Use at most {Agreement.NotesMaxLength} characters.");
        }

        return errors;
    }

    private async Task<List<AgreementSummary>> SummarizeAsync(IQueryable<Agreement> agreements, CancellationToken cancellationToken)
    {
        var page = await agreements.ToListAsync(cancellationToken);
        var ids = page.Select(a => a.SupplierId).Distinct().ToList();
        var suppliers = await db.Suppliers.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);
        return
        [
            .. page.Select(a => new AgreementSummary(
                a.Id, a.Kind, a.Name, a.Reference, new SupplierRef(a.SupplierId, suppliers[a.SupplierId]), a.Status, a.StartsOn, a.EndsOn, a.NoticeBy, AmountOf(a))),
        ];
    }

    private async Task<AgreementDto> ToDtoAsync(Agreement a, CancellationToken cancellationToken)
    {
        var supplier = await db.Suppliers.AsNoTracking().Where(s => s.Id == a.SupplierId).Select(s => s.Name).SingleAsync(cancellationToken);
        var items = await db.AgreementItems.AsNoTracking().Where(l => l.AgreementId == a.Id)
            .Join(db.Items, l => l.ItemId, i => i.Id, (_, i) => i)
            .OrderBy(i => i.Name).ThenBy(i => i.Id)
            .Select(i => new ConfigurationItemSummaryDto(i.Id, i.TypeKey, i.Name, i.Status, i.UpdatedAt, i.LastSeenAt))
            .ToListAsync(cancellationToken);
        return new AgreementDto(
            a.Id, a.Kind, a.Name, a.Reference, new SupplierRef(a.SupplierId, supplier), a.Status, a.StartsOn, a.EndsOn, a.NoticeDays, a.NoticeBy, AmountOf(a), a.Notes, items, a.UpdatedAt,
            EntityTag.Format(a.Version));
    }

    private static AgreementAmount? AmountOf(Agreement a) => a is { Amount: { } value, Currency: { } currency } ? new AgreementAmount(value, currency, a.AmountPer) : null;

    private static string? Trimmed(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static void Add(Dictionary<string, List<string>> errors, string field, string message)
    {
        if (!errors.TryGetValue(field, out var messages))
        {
            errors[field] = messages = [];
        }

        messages.Add(message);
    }

    [LoggerMessage(EventId = 12080, Level = LogLevel.Information, Message = "{Kind} {AgreementId} saved, for {Items} configuration items")]
    private static partial void LogSaved(ILogger logger, AgreementKind kind, Guid agreementId, int items);

    [LoggerMessage(EventId = 12081, Level = LogLevel.Information, Message = "Agreement {AgreementId} deleted")]
    private static partial void LogDeleted(ILogger logger, Guid agreementId);
}
