using Microsoft.Extensions.Options;

namespace Noetrum.Authorization;

internal sealed class SecurityOptionsValidator : IValidateOptions<SecurityOptions>
{
    public ValidateOptionsResult Validate(string? name, SecurityOptions options)
    {
        var failures = new List<string>();

        if (options.BootstrapAdmins.Any(string.IsNullOrWhiteSpace))
        {
            failures.Add("Security:BootstrapAdmins must not contain empty subjects.");
        }

        foreach (var (group, roleKeys) in options.GroupRoleMappings)
        {
            foreach (var key in roleKeys)
            {
                if (!BuiltInRoles.TryGet(key, out var role))
                {
                    failures.Add($"Security:GroupRoleMappings:{group} references unknown role '{key}'.");
                }
                else if (role.IsPrivileged && !options.AllowPrivilegedGroupMappings)
                {
                    failures.Add($"Security:GroupRoleMappings:{group} maps to privileged role '{key}'. Set Security:AllowPrivilegedGroupMappings=true to allow this deliberately.");
                }
            }
        }

        if (options.ServicePrincipalClaims.Any(c => string.IsNullOrWhiteSpace(c.Type) || string.IsNullOrWhiteSpace(c.Value)))
        {
            failures.Add("Security:ServicePrincipalClaims entries need both Type and Value.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
