namespace Noetrum.Modules.Settings.Application;

/// <param name="Value">The value in effect.</param>
/// <param name="DefaultValue">What applies while no value is saved, from server configuration or built in.</param>
/// <param name="IsCustomized">An administrator saved a value, which wins over the default.</param>
/// <param name="IsSwitch">The setting is either on (1) or off (0).</param>
/// <param name="Etag">Send it in If-Match to change or reset the setting.</param>
public sealed record SystemSettingDto(
    string Key,
    string Name,
    string Description,
    int Value,
    int DefaultValue,
    int Minimum,
    int Maximum,
    bool IsCustomized,
    bool IsSwitch,
    string Etag);

public sealed record UpdateSystemSettingRequest(int Value);

public enum SettingsErrorKind
{
    Validation,
    NotFound,
    PreconditionRequired,
    PreconditionFailed,
}

public sealed record SettingsError(SettingsErrorKind Kind, string Message)
{
    public static SettingsError PreconditionRequired { get; } = new(SettingsErrorKind.PreconditionRequired, "Send the current ETag in If-Match.");

    public static SettingsError PreconditionFailed { get; } = new(SettingsErrorKind.PreconditionFailed, "It changed since you read it. Reload it and try again.");

    public static SettingsError NotFound(string key) => new(SettingsErrorKind.NotFound, $"Setting '{key}' does not exist.");
}

public sealed record SettingsResult(SystemSettingDto? Value, SettingsError? Error)
{
    public static implicit operator SettingsResult(SettingsError error) => new(null, error);

    public static implicit operator SettingsResult(SystemSettingDto value) => new(value, null);
}
