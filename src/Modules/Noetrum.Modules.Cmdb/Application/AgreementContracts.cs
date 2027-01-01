using Noetrum.Modules.Cmdb.Domain;

namespace Noetrum.Modules.Cmdb.Application;

/// <param name="Agreements">Contracts and orders with it.</param>
/// <param name="Version">For If-Match.</param>
public sealed record SupplierDto(Guid Id, string Name, string? Contact, string? Notes, int Agreements, DateTimeOffset UpdatedAt, string Version);

public sealed record SaveSupplierRequest(string Name, string? Contact = null, string? Notes = null);

public sealed record SupplierRef(Guid Id, string Name);

/// <param name="NoticeBy">The last day to cancel an open contract, from its end and notice period.</param>
public sealed record AgreementSummary(
    Guid Id, AgreementKind Kind, string Name, string? Reference, SupplierRef Supplier, AgreementStatus Status, DateOnly? StartsOn, DateOnly? EndsOn, DateOnly? NoticeBy, AgreementAmount? Amount);

/// <param name="IsTruncated">Whether more matched than the 200 listed; search to find the others.</param>
public sealed record AgreementList(IReadOnlyList<AgreementSummary> Items, bool IsTruncated);

/// <param name="Version">For If-Match.</param>
public sealed record AgreementDto(
    Guid Id, AgreementKind Kind, string Name, string? Reference, SupplierRef Supplier, AgreementStatus Status, DateOnly? StartsOn, DateOnly? EndsOn, int? NoticeDays, DateOnly? NoticeBy,
    AgreementAmount? Amount, string? Notes, IReadOnlyList<ConfigurationItemSummaryDto> Items, DateTimeOffset UpdatedAt, string Version);

/// <param name="Kind">Can't change later.</param>
/// <param name="Items">Ids of the configuration items it's for, up to 200.</param>
/// <param name="NoticeDays">For contracts: how many days before the end it must be cancelled.</param>
public sealed record SaveAgreementRequest(
    AgreementKind Kind, string Name, Guid SupplierId, AgreementStatus Status = AgreementStatus.Open, string? Reference = null, DateOnly? StartsOn = null, DateOnly? EndsOn = null,
    int? NoticeDays = null, AgreementAmount? Amount = null, string? Notes = null, IReadOnlyList<Guid>? Items = null);
