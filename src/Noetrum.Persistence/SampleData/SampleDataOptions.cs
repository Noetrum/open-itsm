using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Noetrum.Persistence.SampleData;

/// <summary>A sample organisation for demo and test environments (section <c>SampleData</c>).</summary>
public sealed class SampleDataOptions
{
    public const string SectionName = "SampleData";

    /// <summary>
    /// Load the sample organisation at startup, once: only into a database with no work items, configuration items,
    /// knowledge articles, catalog items, SLA policies or automation rules. Runs with the startup seeds, after migrations.
    /// </summary>
    public bool Load { get; set; }

    /// <summary>Loading is refused in the Production environment unless this is also set (the compose demo runs as Production).</summary>
    public bool AllowInProduction { get; set; }

    /// <summary>
    /// The token issuer of the sample people, so the sample realm's users find their own records when they sign in.
    /// Defaults to <c>WebApp:OidcAuthority</c>, then <c>Oidc:Authority</c>.
    /// </summary>
    public string? Issuer { get; set; }
}

internal sealed class SampleDataOptionsValidator(IHostEnvironment environment) : IValidateOptions<SampleDataOptions>
{
    public ValidateOptionsResult Validate(string? name, SampleDataOptions options)
    {
        if (options.Load && environment.IsProduction() && !options.AllowInProduction)
        {
            return ValidateOptionsResult.Fail(
                "SampleData:Load is refused in the Production environment: it adds sample people, tickets and configuration items. Set SampleData:AllowInProduction=true as well for a demo installation.");
        }

        if (options.Load && string.IsNullOrWhiteSpace(options.Issuer))
        {
            return ValidateOptionsResult.Fail("SampleData:Load needs the sample people's token issuer: set SampleData:Issuer (or Oidc:Authority).");
        }

        return ValidateOptionsResult.Success;
    }
}
