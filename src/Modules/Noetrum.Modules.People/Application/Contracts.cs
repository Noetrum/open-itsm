using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.People.Domain;

namespace Noetrum.Modules.People.Application;

/// <param name="Email">Only returned to the person themselves and to holders of <c>people.manage</c>.</param>
public sealed record PersonDto(Guid Id, string DisplayName, string? Email, PersonKind Kind, bool IsActive);

public sealed record PersonNameDto(Guid Id, string DisplayName);

/// <param name="Manager">Who they report to, or null when none is recorded.</param>
/// <param name="ManagerFromDirectory">A directory sync set the manager and may change it. One set by an administrator stays until they clear it.</param>
public sealed record PersonDetailDto(
    Guid Id, string DisplayName, string? Email, PersonKind Kind, bool IsActive, IReadOnlyList<GroupSummaryDto> Groups, PersonSummaryDto? Manager,
    bool ManagerFromDirectory);

public sealed record PersonSummaryDto(Guid Id, string DisplayName);

/// <param name="ManagerId">The new manager, or null to clear it.</param>
public sealed record SetManagerRequest(Guid? ManagerId);

public sealed record GroupSummaryDto(Guid Id, string Key, string Name);

/// <param name="ExternalId">Only returned to holders of <c>groups.manage</c>.</param>
public sealed record GroupDto(Guid Id, string Key, string Name, string? Description, string? ExternalId);

public sealed record GroupMemberDto(Guid PersonId, string DisplayName, MembershipSource Source);

public sealed record GroupDetailDto(Guid Id, string Key, string Name, string? Description, string? ExternalId, IReadOnlyList<GroupMemberDto> Members);

/// <param name="ExternalId">IdP group id as it appears in the groups claim. When set, members are synced from sign-ins.</param>
public sealed record CreateGroupRequest(string? Key, string? Name, string? Description, string? ExternalId);

public enum PeopleErrorKind
{
    Validation,
    NotFound,
    Forbidden,
    Conflict,
}

public sealed record PeopleError(PeopleErrorKind Kind, IReadOnlyDictionary<string, string[]> Errors)
{
    public string Detail => Errors.Values.SelectMany(v => v).FirstOrDefault() ?? Kind.ToString();

    public static PeopleError Invalid(string field, string message) => new(PeopleErrorKind.Validation, new Dictionary<string, string[]> { [field] = [message] });

    public static PeopleError NotFound(string message) => Single(PeopleErrorKind.NotFound, message);

    public static PeopleError Forbidden(string message) => Single(PeopleErrorKind.Forbidden, message);

    public static PeopleError Conflict(string message) => Single(PeopleErrorKind.Conflict, message);

    private static PeopleError Single(PeopleErrorKind kind, string message) => new(kind, new Dictionary<string, string[]> { [string.Empty] = [message] });
}

public sealed record PeopleResult<T>(T? Value, PeopleError? Error)
{
    public static implicit operator PeopleResult<T>(PeopleError error) => new(default, error);

    public static implicit operator PeopleResult<T>(T value) => new(value, null);
}
