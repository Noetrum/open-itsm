using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.Cmdb.Domain;

/// <param name="Quantity">Devices it's good for; null for any number.</param>
/// <param name="StartsOn">The first day it counts; null when it always did.</param>
/// <param name="ExpiresOn">The last day it counts; null when it doesn't end.</param>
/// <param name="Reference">Such as an order or agreement number. Not for licence keys.</param>
public sealed record LicencePurchase(int? Quantity, DateOnly? StartsOn = null, DateOnly? ExpiresOn = null, string? Reference = null)
{
    public const int MaxQuantity = 10_000_000;
    public const int ReferenceMaxLength = 200;

    public bool IsValidOn(DateOnly day) => (StartsOn is not { } first || first <= day) && (ExpiresOn is not { } last || last >= day);
}

/// <summary>The right to use one or more programs, bought once or many times, to compare with the devices that have them.</summary>
[Audited("cmdb.licence")]
public sealed class SoftwareLicence(Guid id, DateTimeOffset createdAt)
{
    public const int NameMaxLength = 200;
    public const int NotesMaxLength = 2000;
    public const int MaxPurchases = 50;
    public const int MaxProducts = 100;
    public const int MaxLicences = 2000;

    public Guid Id { get; private init; } = id;

    public string Name { get; private set; } = string.Empty;

    public string? Notes { get; private set; }

    public List<LicencePurchase> Purchases { get; private set; } = [];

    [AuditIgnore]
    public DateTimeOffset CreatedAt { get; private init; } = createdAt;

    [AuditIgnore]
    public DateTimeOffset UpdatedAt { get; private set; } = createdAt;

    [AuditIgnore]
    public ulong Version { get; private set; }

    /// <summary>How many devices it's good for on a day; null for any number.</summary>
    public long? OwnedOn(DateOnly day)
    {
        var valid = Purchases.Where(p => p.IsValidOn(day)).ToList();
        return valid.Any(p => p.Quantity is null) ? null : valid.Sum(p => (long)(p.Quantity ?? 0));
    }

    public void Replace(string name, string? notes, IReadOnlyList<LicencePurchase> purchases, DateTimeOffset now) =>
        (Name, Notes, Purchases, UpdatedAt) = (name, notes, [.. purchases], now);
}

/// <summary>A program a licence covers. At most one licence covers a program, so an installation never uses two.</summary>
[Audited("cmdb.licence_product")]
public sealed class LicensedProduct(Guid id, Guid licenceId, Guid titleId)
{
    public Guid Id { get; private init; } = id;

    public Guid LicenceId { get; private init; } = licenceId;

    public Guid TitleId { get; private init; } = titleId;
}
