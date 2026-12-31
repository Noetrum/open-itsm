namespace Noetrum.Modules.People.Contracts;

/// <param name="Subject">Their identity-provider subject.</param>
/// <param name="GroupIds">Groups in the directory that they belong to.</param>
/// <param name="RoleGroups">The identity provider groups that gave them roles when they last signed in.</param>
public sealed record PersonSignIn(Guid Id, string Subject, IReadOnlySet<Guid> GroupIds, IReadOnlyList<string> RoleGroups);

/// <summary>What decides people's permissions, for working them out while they aren't signed in.</summary>
public interface ISignInDirectory
{
    /// <summary>Active people only: anyone else, and integrations, are left out.</summary>
    Task<IReadOnlyList<PersonSignIn>> GetActivePeopleAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);
}
