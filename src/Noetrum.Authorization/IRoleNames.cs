namespace Noetrum.Authorization;

/// <summary>A role as something to pick from: what it's called, not what it grants.</summary>
public sealed record RoleName(string Key, string Name);

/// <summary>Every built-in and custom role by name, for configuration that is limited to some roles.</summary>
public interface IRoleNames
{
    Task<IReadOnlyList<RoleName>> ListAsync(CancellationToken cancellationToken);
}
