namespace Noetrum.Modules.People.Application;

public sealed class PeopleOptions
{
    public const string SectionName = "People";

    /// <summary>
    /// How often a signed-in person's memberships in IdP-linked groups are reconciled with their
    /// token's group claims, and how often "last seen" is refreshed. Zero reconciles on every request.
    /// </summary>
    public TimeSpan ClaimSyncInterval { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Claim holding the display name; falls back to <c>preferred_username</c>, then the subject.</summary>
    public string DisplayNameClaimType { get; set; } = "name";

    public string EmailClaimType { get; set; } = "email";

    /// <summary>Claim saying the identity provider checked the address (OIDC <c>email_verified</c>).</summary>
    public string EmailVerifiedClaimType { get; set; } = "email_verified";

    /// <summary>
    /// Lets email intake match senders by addresses the identity provider didn't mark verified. Off by default:
    /// an unverified address could be anyone's. Turn it on only for providers that never send
    /// <c>email_verified</c> but control the address themselves (Microsoft Entra ID work accounts, for example).
    /// </summary>
    public bool TrustUnverifiedEmail { get; set; }

    public string IssuerClaimType { get; set; } = "iss";

    internal bool IsValid() => ClaimSyncInterval >= TimeSpan.Zero && ClaimSyncInterval <= TimeSpan.FromDays(1)
        && !string.IsNullOrWhiteSpace(DisplayNameClaimType) && !string.IsNullOrWhiteSpace(EmailClaimType) && !string.IsNullOrWhiteSpace(EmailVerifiedClaimType) && !string.IsNullOrWhiteSpace(IssuerClaimType);
}
