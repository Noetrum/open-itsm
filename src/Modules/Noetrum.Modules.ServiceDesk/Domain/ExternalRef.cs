using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.ServiceDesk.Domain;

/// <summary>
/// Links a work item to its id in another system. <see cref="Source"/> is the integration client that made the
/// link, so each integration has its own namespace and can't claim or move another's ids.
/// </summary>
[Audited("servicedesk.external_ref")]
public sealed class ExternalRef(Guid id, Guid workItemId, string source, string externalId, DateTimeOffset createdAt)
{
    public const int SourceMaxLength = 200;
    public const int ExternalIdMaxLength = 200;

    public Guid Id { get; private init; } = id;

    public Guid WorkItemId { get; private init; } = workItemId;

    public string Source { get; private init; } = source;

    public string ExternalId { get; private init; } = externalId;

    public DateTimeOffset CreatedAt { get; private init; } = createdAt;

    /// <summary>1-200 printable characters, no slashes (it travels in a URL path) and no leading or trailing spaces.</summary>
    public static bool IsValidExternalId(string? externalId) =>
        externalId is { Length: > 0 and <= ExternalIdMaxLength }
        && externalId.Trim().Length == externalId.Length
        && !externalId.Any(c => char.IsControl(c) || c is '/' or '\\');
}
