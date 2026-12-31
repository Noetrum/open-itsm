using Amazon;
using Amazon.EC2;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using Microsoft.Extensions.Options;

namespace Noetrum.Connectors.Aws;

/// <summary>Finds the credentials to start from.</summary>
internal delegate AWSCredentials AwsCredentialSource();

/// <summary>Makes the AWS SDK's clients, which send through <see cref="IHttpClientFactory"/>.</summary>
internal sealed class AwsClients(IHttpClientFactory httpClientFactory, AwsCredentialSource credentials, IOptions<AwsOptions> options)
{
    public const string HttpClientName = "Aws";

    private const int MaxRetries = 5;

    private readonly SdkHttpClientFactory _http = new(httpClientFactory);

    public IAmazonEC2 Ec2(AWSCredentials account, string region) => new AmazonEC2Client(account, Configure(new AmazonEC2Config(), region));

    /// <summary>Credentials for each account to read. Those of a role last an hour, so ask again for each run.</summary>
    public async IAsyncEnumerable<AWSCredentials> GetAccountsAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var own = credentials();
        if (settings.Roles.Count == 0)
        {
            yield return own;
            yield break;
        }

        using var sts = new AmazonSecurityTokenServiceClient(own, Configure(new AmazonSecurityTokenServiceConfig(), settings.HomeRegion));
        foreach (var role in settings.Roles)
        {
            var request = new AssumeRoleRequest { RoleArn = role, RoleSessionName = "noetrum-aws-connector" };
            if (!string.IsNullOrEmpty(settings.ExternalId))
            {
                request.ExternalId = settings.ExternalId;
            }

            yield return (await sts.AssumeRoleAsync(request, cancellationToken)).Credentials;
        }
    }

    private T Configure<T>(T config, string region)
        where T : ClientConfig
    {
        config.RegionEndpoint = RegionEndpoint.GetBySystemName(region);
        config.HttpClientFactory = _http;
        config.MaxErrorRetry = MaxRetries;
        return config;
    }

    private sealed class SdkHttpClientFactory(IHttpClientFactory factory) : HttpClientFactory
    {
        public override HttpClient CreateHttpClient(IClientConfig clientConfig) => factory.CreateClient(HttpClientName);

        // IHttpClientFactory already keeps and renews the connections.
        public override bool UseSDKHttpClientCaching(IClientConfig clientConfig) => false;
    }
}
