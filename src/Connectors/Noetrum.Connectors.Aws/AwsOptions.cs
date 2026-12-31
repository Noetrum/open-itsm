using System.Text.RegularExpressions;

namespace Noetrum.Connectors.Aws;

/// <summary>Which accounts and regions to read. The credentials aren't here: the AWS SDK finds them where it always does.</summary>
internal sealed partial class AwsOptions
{
    public const string SectionName = "Aws";

    /// <summary>ARNs of the roles to read with, one for each account. Empty for the account the credentials belong to.</summary>
    public IList<string> Roles { get; } = [];

    /// <summary>What the roles' trust policies ask for as <c>sts:ExternalId</c>, if they do.</summary>
    public string? ExternalId { get; set; }

    /// <summary>Codes of the regions to read. Empty for all that are enabled in each account.</summary>
    public IList<string> Regions { get; } = [];

    /// <summary>Where to assume roles and ask which regions there are.</summary>
    public string HomeRegion { get; set; } = "us-east-1";

    /// <summary>The configuration item type for instances: <c>server</c> or another type derived from hardware.</summary>
    public string ServerType { get; set; } = "server";

    internal bool IsValid() =>
        Roles.All(r => RoleArn().IsMatch(r)) && Regions.All(r => RegionCode().IsMatch(r)) && RegionCode().IsMatch(HomeRegion) && !string.IsNullOrWhiteSpace(ServerType);

    [GeneratedRegex(@"^arn:aws[a-z-]*:iam::[0-9]{12}:role/[\w+=,.@/-]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex RoleArn();

    /// <summary>It becomes part of the host name that's called.</summary>
    [GeneratedRegex(@"^[a-z]{2,}(-[a-z]+)+-[0-9]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex RegionCode();
}
