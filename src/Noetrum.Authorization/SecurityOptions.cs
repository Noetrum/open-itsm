using System.ComponentModel.DataAnnotations;

namespace Noetrum.Authorization;

public sealed class SecurityOptions
{
    public const string SectionName = "Security";

    /// <summary>
    /// OIDC subjects granted System Administrator so the first admin can sign in and assign real roles.
    /// Remove entries once proper assignments exist; every use is logged at Warning.
    /// </summary>
    public string[] BootstrapAdmins { get; set; } = [];

    [Required]
    public string SubjectClaimType { get; set; } = "sub";

    [Required]
    public string GroupClaimType { get; set; } = "groups";

    /// <summary>IdP group (claim value) → built-in role keys.</summary>
    public Dictionary<string, string[]> GroupRoleMappings { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Privileged roles cannot be granted through group mappings unless this is explicitly enabled.</summary>
    public bool AllowPrivilegedGroupMappings { get; set; }

    /// <summary>
    /// Extra claim type/value pairs that identify a token as a service principal (client credentials).
    /// Entra ID app-only tokens (<c>idtyp=app</c>) are always recognized.
    /// </summary>
    public ClaimMatch[] ServicePrincipalClaims { get; set; } = [];

    /// <summary>
    /// Claims holding a service principal's client (application) id, checked in order: <c>azp</c> (OIDC,
    /// Entra v2, Keycloak), <c>appid</c> (Entra v1) and <c>client_id</c> (RFC 9068). Values are added to these defaults.
    /// </summary>
    public string[] ClientIdClaimTypes { get; set; } = ["azp", "appid", "client_id"];
}

public sealed record ClaimMatch(string Type, string Value);
