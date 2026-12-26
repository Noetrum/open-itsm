using System.Security.Claims;
using Noetrum.Authorization;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.People.Domain;

namespace Noetrum.Modules.People.Application;

/// <summary>What the token says about the caller, bounded to the column sizes we store.</summary>
public sealed record SignInProfile(
    string Issuer,
    string Subject,
    PersonKind Kind,
    string DisplayName,
    string? Email,
    IReadOnlySet<string> Groups,
    bool GroupsComplete,
    bool EmailVerified = false)
{
    /// <remarks>Reads claims directly (not <see cref="ICurrentCaller"/>) because permission resolution depends on the current person.</remarks>
    public static SignInProfile? From(ClaimsPrincipal user, PeopleOptions options, SecurityOptions security)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(security);

        if (user.Identity?.IsAuthenticated != true ||
            user.FindFirst(security.SubjectClaimType)?.Value is not { Length: > 0 and <= Person.SubjectMaxLength } subject)
        {
            return null;
        }

        var issuer = user.FindFirst(options.IssuerClaimType)?.Value ?? string.Empty;
        if (issuer.Length > Person.IssuerMaxLength)
        {
            return null;
        }

        var name = FirstNonBlank(user.FindFirst(options.DisplayNameClaimType)?.Value, user.FindFirst("preferred_username")?.Value, subject)!;
        var email = FirstNonBlank(user.FindFirst(options.EmailClaimType)?.Value);
        if (email is not null && (email.Length > Person.EmailMaxLength || !email.Contains('@', StringComparison.Ordinal)))
        {
            email = null;
        }

        // Entra ID replaces the groups claim with a pointer once a user is in too many groups ("overage").
        // Reconciling against a truncated list would wrongly remove memberships, so sync is skipped.
        var overage = user.HasClaim(c => c.Type == "hasgroups") ||
            user.FindAll("_claim_names").Any(c => c.Value.Contains("groups", StringComparison.Ordinal));

        return new SignInProfile(
            issuer,
            subject,
            ServicePrincipals.IsServicePrincipal(user, security) ? PersonKind.Service : PersonKind.Person,
            Truncate(name, Person.DisplayNameMaxLength),
            email,
            user.FindAll(security.GroupClaimType).Select(c => c.Value).ToHashSet(StringComparer.Ordinal),
            GroupsComplete: !overage,
            EmailVerified: email is not null && IsTrue(user.FindFirst(options.EmailVerifiedClaimType)?.Value));
    }

    // OIDC sends a JSON boolean, which .NET surfaces as the string "true"; anything else counts as unverified.
    private static bool IsTrue(string? value) => string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);

    private static string? FirstNonBlank(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
