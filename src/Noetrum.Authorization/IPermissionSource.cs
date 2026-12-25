namespace Noetrum.Authorization;

/// <summary>Implemented by each module to publish the permissions it enforces.</summary>
public interface IPermissionSource
{
    IEnumerable<PermissionDefinition> GetPermissions();
}
