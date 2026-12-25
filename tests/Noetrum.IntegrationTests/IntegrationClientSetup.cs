using System.Net;

namespace Noetrum.IntegrationTests;

/// <summary>Registers integration clients through the API, as an administrator would.</summary>
internal static class IntegrationClientSetup
{
    /// <summary>Registers <paramref name="clientId"/> and grants it <paramref name="permissions"/>. <paramref name="admin"/> needs integrations.manage and roles.assign(_privileged).</summary>
    public static async Task RegisterAsync(ApiClient admin, string clientId, params string[] permissions)
    {
        var created = await admin.PostAsync("/api/v1/integrations/clients", new { clientId, name = $"Client {clientId}" });
        Assert.True(created.StatusCode == HttpStatusCode.Created, await created.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        if (permissions.Length == 0)
        {
            return;
        }

        var path = $"/api/v1/integrations/clients/{Uri.EscapeDataString(clientId)}/permissions";
        var current = await admin.GetAsync(path);
        var granted = await admin.SendIfMatchAsync(HttpMethod.Put, path, new { permissions }, current.Headers.ETag?.ToString() ?? string.Empty);
        Assert.True(granted.StatusCode == HttpStatusCode.OK, await granted.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }
}

/// <summary>Gives test personas roles that can't come from IdP groups (privileged ones), as time-bound assignments.</summary>
internal static class RoleSetup
{
    public static async Task AssignAsync(ApiClient root, ApiClient person, string roleKey)
    {
        var me = await person.GetJsonAsync<Noetrum.Modules.Access.MeResponse>("/api/v1/me");
        if (me.Roles.Contains(roleKey))
        {
            return;
        }

        var personId = await person.PersonIdAsync();
        var response = await root.PostAsync("/api/v1/role-assignments", new { roleKey, personId, expiresAt = DateTimeOffset.UtcNow.AddDays(1) });
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }
}
