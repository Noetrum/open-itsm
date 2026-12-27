namespace Noetrum.Modules.People.Application;

/// <param name="Issuer">The <c>iss</c> claim of the tokens these people sign in with.</param>
/// <param name="SubjectClaim">
/// The claim the subjects are values of, such as <c>oid</c> for Microsoft Entra ID. Refused unless sign-ins are
/// identified by the same claim (<c>Security:SubjectClaimType</c>), because everyone would get a second record.
/// </param>
public sealed record DirectorySyncRequest(string Issuer, string SubjectClaim, IReadOnlyList<DirectoryPersonEntry> People);

/// <param name="Subject">The value of the subject claim this person signs in with.</param>
/// <param name="IsActive">
/// False deactivates the person: they keep their history but have no access. Their other fields are then left as they
/// are, and someone Noetrum doesn't know isn't created.
/// </param>
/// <param name="DisplayName">Required for active people.</param>
/// <param name="EmailVerified">The directory vouches for the address, so email intake may match it.</param>
/// <param name="ManagerSubject">Subject of the person they report to, who must exist and be active; null for none.</param>
public sealed record DirectoryPersonEntry(
    string Subject, bool IsActive, string? DisplayName = null, string? Email = null, bool EmailVerified = false, string? ManagerSubject = null);

/// <param name="Issuer">The <c>iss</c> claim of the tokens these people sign in with.</param>
/// <param name="SubjectClaim">As for syncing people: must be the claim sign-ins are identified by.</param>
/// <param name="Subjects">Everyone in the directory's group, including through nested groups. Empty removes all synced members.</param>
public sealed record DirectoryMembersRequest(string Issuer, string SubjectClaim, IReadOnlyList<string> Subjects);

/// <param name="Unknown">How many subjects have no person in Noetrum. They're skipped, and added by a later sync once they have one.</param>
public sealed record DirectoryMembersResponse(int Added, int Removed, int Unknown);

/// <summary>What became of one entry of a directory sync.</summary>
/// <remarks>Extensible: clients should tolerate outcomes added later.</remarks>
public enum DirectorySyncOutcome
{
    Created = 0,
    Updated = 1,
    Unchanged = 2,
    Failed = 3,
}

/// <param name="PersonId">Null when the entry failed, or named an inactive person Noetrum doesn't know.</param>
/// <param name="Errors">Why the entry failed, by field (empty key for the entry as a whole).</param>
public sealed record DirectorySyncResult(string Subject, DirectorySyncOutcome Outcome, Guid? PersonId, IReadOnlyDictionary<string, string[]>? Errors = null);

public sealed record DirectorySyncResponse(IReadOnlyList<DirectorySyncResult> People);

public sealed record DirectoryPersonDto(Guid Id, string Issuer, string Subject, bool IsActive);

/// <param name="Next">Send as <c>after</c> for the next page; null on the last one.</param>
public sealed record DirectoryPeoplePage(IReadOnlyList<DirectoryPersonDto> People, Guid? Next);
