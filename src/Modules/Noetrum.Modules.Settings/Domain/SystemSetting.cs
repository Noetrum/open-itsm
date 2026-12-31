using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.Settings.Domain;

/// <summary>A value an administrator saved for a setting. Settings still on their default have no row.</summary>
[Audited("settings.setting")]
public sealed class SystemSetting(string key, int value)
{
    public string Key { get; private init; } = key;

    public int Value { get; set; } = value;

    [AuditIgnore]
    public ulong Version { get; private set; }
}
