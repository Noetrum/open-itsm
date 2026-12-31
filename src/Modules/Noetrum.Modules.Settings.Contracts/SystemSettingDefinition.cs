namespace Noetrum.Modules.Settings.Contracts;

/// <summary>
/// A whole-number setting administrators can change while the app runs. Modules register one as a singleton for each
/// setting they own.
/// </summary>
/// <param name="Key">Stable key, e.g. <c>cmdb.max_links_per_work_item</c>. Never rename once released: saved values and audit entries use it.</param>
/// <param name="Minimum">Lowest value allowed.</param>
/// <param name="Maximum">Highest value allowed: what the server can take, whatever an administrator would like.</param>
/// <param name="Default">The value while none is saved, usually from server configuration. Read each time, so a configuration reload applies.</param>
/// <param name="IsSwitch">It's either on (1) or off (0), and shown that way.</param>
public sealed record SystemSettingDefinition(string Key, string Name, string Description, int Minimum, int Maximum, Func<int> Default, bool IsSwitch = false);
