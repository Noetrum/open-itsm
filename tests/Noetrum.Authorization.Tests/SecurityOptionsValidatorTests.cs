namespace Noetrum.Authorization.Tests;

public sealed class SecurityOptionsValidatorTests
{
    private static readonly SecurityOptionsValidator Validator = new();

    [Fact]
    public void Defaults_are_valid()
    {
        Assert.True(Validator.Validate(null, new SecurityOptions()).Succeeded);
    }

    [Fact]
    public void Unknown_role_in_mapping_fails()
    {
        var result = Validator.Validate(null, new SecurityOptions { GroupRoleMappings = { ["g"] = ["superuser"] } });

        Assert.True(result.Failed);
        Assert.Contains("superuser", result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void Privileged_role_in_mapping_fails_without_opt_in()
    {
        var options = new SecurityOptions { GroupRoleMappings = { ["g"] = ["security_admin"] } };

        Assert.True(Validator.Validate(null, options).Failed);

        options.AllowPrivilegedGroupMappings = true;
        Assert.True(Validator.Validate(null, options).Succeeded);
    }

    [Fact]
    public void Blank_bootstrap_admin_fails()
    {
        Assert.True(Validator.Validate(null, new SecurityOptions { BootstrapAdmins = [" "] }).Failed);
    }
}
