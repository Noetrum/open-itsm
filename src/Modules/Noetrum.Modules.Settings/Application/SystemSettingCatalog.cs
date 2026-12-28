using Noetrum.Modules.Settings.Contracts;

namespace Noetrum.Modules.Settings.Application;

/// <summary>Every setting the modules registered, by key.</summary>
public sealed class SystemSettingCatalog
{
    private readonly Dictionary<string, SystemSettingDefinition> _byKey;

    public SystemSettingCatalog(IEnumerable<SystemSettingDefinition> definitions)
    {
        _byKey = definitions.ToDictionary(d => d.Key, StringComparer.Ordinal);
        All = [.. _byKey.Values.OrderBy(d => d.Key, StringComparer.Ordinal)];
    }

    public IReadOnlyList<SystemSettingDefinition> All { get; }

    public SystemSettingDefinition? Find(string key) => _byKey.GetValueOrDefault(key);

    /// <summary>The value in effect. A saved value outside the range (a later release may narrow it) counts as the nearest allowed one.</summary>
    public static int Effective(SystemSettingDefinition definition, int? saved)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return saved is { } value ? Math.Clamp(value, definition.Minimum, definition.Maximum) : definition.Default();
    }
}
