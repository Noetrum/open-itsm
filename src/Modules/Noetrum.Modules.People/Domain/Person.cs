using Noetrum.Modules.People.Contracts;
using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.People.Domain;

/// <summary>Someone (or some integration) known to the system, identified by their identity provider subject.</summary>
[Audited("people.person")]
public sealed class Person
{
    public const int DisplayNameMaxLength = 200;
    public const int EmailMaxLength = 320;
    public const int SubjectMaxLength = 255;
    public const int IssuerMaxLength = 500;

    private Person(Guid id, string issuer, string subject, PersonKind kind, string displayName, string? email, DateTimeOffset createdAt)
    {
        Id = id;
        Issuer = issuer;
        Subject = subject;
        Kind = kind;
        DisplayName = displayName;
        Email = email;
        CreatedAt = createdAt;
        LastSeenAt = createdAt;
        IsActive = true;
    }

    public Guid Id { get; private init; }

    /// <summary>Token issuer (<c>iss</c>); empty when the token has none.</summary>
    public string Issuer { get; private init; }

    public string Subject { get; private init; }

    public PersonKind Kind { get; private init; }

    public string DisplayName { get; private set; }

    [AuditRedact]
    public string? Email { get; private set; }

    /// <summary>
    /// Whether the identity provider vouched for <see cref="Email"/> (<c>email_verified</c>). Only verified
    /// addresses identify a sender to email intake, unless <c>People:TrustUnverifiedEmail</c> is set.
    /// </summary>
    public bool EmailVerified { get; private set; }

    public bool IsActive { get; private set; }

    /// <summary>Who they report to, set by an administrator. Approval policies can send requests to this person.</summary>
    public Guid? ManagerId { get; private set; }

    public DateTimeOffset CreatedAt { get; private init; }

    [AuditIgnore]
    public DateTimeOffset LastSeenAt { get; private set; }

    /// <summary>When group memberships were last reconciled with the token's group claims.</summary>
    [AuditIgnore]
    public DateTimeOffset? ClaimsSyncedAt { get; private set; }

    public static Person Create(Guid id, string issuer, string subject, PersonKind kind, string displayName, string? email, DateTimeOffset now, bool emailVerified = false) =>
        new(id, issuer, subject, kind, displayName, email, now) { EmailVerified = email is not null && emailVerified };

    public void UpdateProfile(string displayName, string? email, bool emailVerified)
    {
        DisplayName = displayName;
        Email = email;
        EmailVerified = email is not null && emailVerified;
    }

    public void SetManager(Guid? managerId) => ManagerId = managerId;

    public void MarkSeen(DateTimeOffset now) => LastSeenAt = now;

    public void MarkClaimsSynced(DateTimeOffset now) => ClaimsSyncedAt = now;
}
