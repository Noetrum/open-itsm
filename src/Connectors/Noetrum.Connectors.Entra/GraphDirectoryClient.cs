using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Connectors.Graph;

namespace Noetrum.Connectors.Entra;

/// <summary>Reads users, their managers and group members from Microsoft Graph with client credentials.</summary>
internal sealed class GraphDirectoryClient(
    IHttpClientFactory httpClientFactory, IOptions<EntraOptions> options, TimeProvider timeProvider, ILogger<GraphDirectoryClient> logger)
    : GraphClient(httpClientFactory, options.Value, timeProvider, logger)
{
    private readonly ILogger _logger = logger;

    public async Task<IReadOnlyList<EntraUser>> GetUsersAsync(CancellationToken cancellationToken)
    {
        var users = await ReadAllAsync<GraphUser>(
            "users?$select=id,displayName,mail,accountEnabled,userType&$expand=manager($select=id)&$top=999", cancellationToken);
        LogRead(_logger, users.Count, "users");
        return [.. users.Select(u => new EntraUser(
            u.Id,
            u.DisplayName,
            u.Mail,
            // Guessing would either lock people out or keep leavers' access.
            u.AccountEnabled ?? throw new InvalidOperationException("Microsoft Graph didn't say which accounts are enabled. Grant the app registration User.Read.All."),
            IsGuest: string.Equals(u.UserType, "Guest", StringComparison.OrdinalIgnoreCase),
            u.Manager?.Id))];
    }

    /// <summary>Ids of the users in a group, directly or through nested groups; null when the group doesn't exist.</summary>
    public async Task<IReadOnlySet<string>?> GetGroupMemberIdsAsync(string groupId, CancellationToken cancellationToken)
    {
        // Filtering members to users is an "advanced query", which needs $count and the ConsistencyLevel header.
        List<GraphReference> members;
        try
        {
            members = await ReadAllAsync<GraphReference>(
                $"groups/{Uri.EscapeDataString(groupId)}/transitiveMembers/microsoft.graph.user?$select=id&$count=true&$top=999", cancellationToken);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        LogRead(_logger, members.Count, "group members");
        return members.Select(m => m.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private sealed record GraphReference(string Id);

    private sealed record GraphUser(string Id, string? DisplayName, string? Mail, bool? AccountEnabled, string? UserType, GraphReference? Manager);
}

/// <param name="Id">The object id, which is the <c>oid</c> claim in the user's tokens.</param>
internal sealed record EntraUser(string Id, string? DisplayName, string? Mail, bool IsEnabled, bool IsGuest, string? ManagerId);
