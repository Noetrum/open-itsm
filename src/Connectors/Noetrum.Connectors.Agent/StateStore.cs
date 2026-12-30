using System.Text;
using System.Text.Json;

namespace Noetrum.Connectors.Agent;

internal sealed record StoredKey(string Value, DateTimeOffset IssuedAt, DateTimeOffset ExpiresAt)
{
    /// <summary>Halfway, so a device has weeks to be switched on in between.</summary>
    public bool IsDueForRenewal(DateTimeOffset now) => now >= IssuedAt + ((ExpiresAt - IssuedAt) / 2);
}

/// <summary>What the agent remembers between runs.</summary>
/// <param name="Device">What identified the device when it enrolled.</param>
/// <param name="MacAddress">The network adapter reported last, to keep to it while it's there.</param>
/// <param name="NextKey">A renewed key that hasn't been used yet. The current one works until then.</param>
internal sealed record AgentState(Uri Server, string ExternalId, DeviceKeys Device, string? MacAddress, StoredKey Key, StoredKey? NextKey = null)
{
    /// <summary>
    /// False on a computer that was cloned from this one with the agent on it, which would otherwise report under the same id. Network
    /// adapters don't count: they change in the same computer.
    /// </summary>
    public bool IsOf(DeviceKeys device) =>
        Device.Serial is not null && device.Serial is not null ? Device.Serial == device.Serial
        : Device.Machine is null || device.Machine is null || Device.Machine == device.Machine;
}

internal sealed class StateStore(StateDirectory directory)
{
    public async Task<AgentState?> LoadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(directory.StatePath))
        {
            return null;
        }

        await using var file = File.OpenRead(directory.StatePath);
        return await JsonSerializer.DeserializeAsync<AgentState>(file, cancellationToken: cancellationToken);
    }

    public Task SaveAsync(AgentState state, CancellationToken cancellationToken) =>
        StateDirectory.WriteAsync(directory.StatePath, JsonSerializer.SerializeToUtf8Bytes(state), cancellationToken);

    public async Task<string?> LoadEnrolmentKeyAsync(CancellationToken cancellationToken) =>
        File.Exists(directory.EnrolmentKeyPath) && (await File.ReadAllTextAsync(directory.EnrolmentKeyPath, cancellationToken)).Trim() is { Length: > 0 } key ? key : null;

    /// <returns>Whether there was one.</returns>
    public bool ForgetEnrolmentKey()
    {
        var existed = File.Exists(directory.EnrolmentKeyPath);
        File.Delete(directory.EnrolmentKeyPath);
        return existed;
    }

    public async Task ConfigureAsync(Uri server, string? enrolmentKey, CancellationToken cancellationToken)
    {
        directory.Prepare();
        var settings = JsonSerializer.SerializeToUtf8Bytes(new { Noetrum = new { Url = server } });
        await StateDirectory.WriteAsync(directory.SettingsPath, settings, cancellationToken);
        if (enrolmentKey is not null)
        {
            await StateDirectory.WriteAsync(directory.EnrolmentKeyPath, Encoding.UTF8.GetBytes(enrolmentKey), cancellationToken);
        }
    }
}
