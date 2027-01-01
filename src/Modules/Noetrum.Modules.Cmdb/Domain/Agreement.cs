using System.Text.Json.Serialization;
using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.Cmdb.Domain;

/// <summary>A company things are bought from or maintained by.</summary>
[Audited("cmdb.supplier")]
public sealed class Supplier(Guid id, DateTimeOffset createdAt)
{
    public const int NameMaxLength = 200;
    public const int ContactMaxLength = 1000;
    public const int NotesMaxLength = 2000;
    public const int MaxSuppliers = 2000;

    public Guid Id { get; private init; } = id;

    public string Name { get; private set; } = string.Empty;

    /// <summary>How to reach them, as free text: support numbers, account managers, portals.</summary>
    public string? Contact { get; private set; }

    public string? Notes { get; private set; }

    [AuditIgnore]
    public DateTimeOffset CreatedAt { get; private init; } = createdAt;

    [AuditIgnore]
    public DateTimeOffset UpdatedAt { get; private set; } = createdAt;

    [AuditIgnore]
    public ulong Version { get; private set; }

    public void Replace(string name, string? contact, string? notes, DateTimeOffset now) => (Name, Contact, Notes, UpdatedAt) = (name, contact, notes, now);
}

/// <remarks>May gain values.</remarks>
[JsonConverter(typeof(JsonStringEnumConverter<AgreementKind>))]
public enum AgreementKind
{
    /// <summary>Runs for a time: support, maintenance, a lease or a subscription.</summary>
    Contract = 0,

    /// <summary>Something bought once.</summary>
    Order = 1,
}

/// <remarks>May gain values.</remarks>
[JsonConverter(typeof(JsonStringEnumConverter<AgreementStatus>))]
public enum AgreementStatus
{
    /// <summary>A contract in force, or an order that hasn't arrived.</summary>
    Open = 0,

    /// <summary>A contract that ended, or an order that was received.</summary>
    Done = 1,

    Cancelled = 2,
}

/// <remarks>May gain values.</remarks>
[JsonConverter(typeof(JsonStringEnumConverter<AmountPeriod>))]
public enum AmountPeriod
{
    Once = 0,
    Month = 1,
    Year = 2,
}

/// <param name="Currency">Three letters, such as EUR.</param>
/// <param name="Per">What the amount is paid for: once, or each month or year.</param>
public sealed record AgreementAmount(decimal Value, string Currency, AmountPeriod Per = AmountPeriod.Once)
{
    public const decimal Max = 1_000_000_000_000m;
}

/// <summary>A contract or an order, with the configuration items it's for.</summary>
[Audited("cmdb.agreement")]
public sealed class Agreement(Guid id, AgreementKind kind, Guid supplierId, DateTimeOffset createdAt)
{
    public const int NameMaxLength = 200;
    public const int ReferenceMaxLength = 200;
    public const int NotesMaxLength = 4000;
    public const int MaxNoticeDays = 1000;
    public const int MaxItems = 200;

    public Guid Id { get; private init; } = id;

    public AgreementKind Kind { get; private init; } = kind;

    public Guid SupplierId { get; private set; } = supplierId;

    public string Name { get; private set; } = string.Empty;

    /// <summary>The supplier's or your own number for it.</summary>
    public string? Reference { get; private set; }

    public AgreementStatus Status { get; private set; }

    /// <summary>The first day of a contract, or the day of an order.</summary>
    public DateOnly? StartsOn { get; private set; }

    /// <summary>The last day of a contract, or the day an order is expected.</summary>
    public DateOnly? EndsOn { get; private set; }

    /// <summary>How long before its end a contract must be cancelled.</summary>
    public int? NoticeDays { get; private set; }

    public decimal? Amount { get; private set; }

    public string? Currency { get; private set; }

    public AmountPeriod AmountPer { get; private set; }

    public string? Notes { get; private set; }

    [AuditIgnore]
    public DateTimeOffset CreatedAt { get; private init; } = createdAt;

    [AuditIgnore]
    public DateTimeOffset UpdatedAt { get; private set; } = createdAt;

    [AuditIgnore]
    public ulong Version { get; private set; }

    /// <summary>The last day to give notice, while that still matters.</summary>
    public DateOnly? NoticeBy => Status == AgreementStatus.Open && NoticeDays is { } days && EndsOn is { } end && end.DayNumber >= days ? end.AddDays(-days) : null;

    public void Replace(
        Guid supplierId, string name, string? reference, AgreementStatus status, DateOnly? startsOn, DateOnly? endsOn, int? noticeDays, AgreementAmount? amount, string? notes, DateTimeOffset now)
    {
        (SupplierId, Name, Reference, Status, StartsOn, EndsOn, NoticeDays, Notes, UpdatedAt) = (supplierId, name, reference, status, startsOn, endsOn, noticeDays, notes, now);
        (Amount, Currency, AmountPer) = (amount?.Value, amount?.Currency, amount?.Per ?? AmountPeriod.Once);
    }
}

/// <summary>A configuration item an agreement is for.</summary>
[Audited("cmdb.agreement_item")]
public sealed class AgreementItem(Guid id, Guid agreementId, Guid itemId)
{
    public Guid Id { get; private init; } = id;

    public Guid AgreementId { get; private init; } = agreementId;

    public Guid ItemId { get; private init; } = itemId;
}
