namespace Noetrum.Modules.Cmdb.Application;

public enum CmdbErrorKind
{
    Validation,
    NotFound,
    Forbidden,
    Conflict,
    PreconditionRequired,
    PreconditionFailed,
}

public sealed record CmdbError(CmdbErrorKind Kind, IReadOnlyDictionary<string, string[]> Errors)
{
    public static CmdbError PreconditionRequired { get; } = Of(CmdbErrorKind.PreconditionRequired, "Send the current ETag in If-Match.");

    public static CmdbError PreconditionFailed { get; } = Of(CmdbErrorKind.PreconditionFailed, "It changed since you read it. Reload it and try again.");

    public static CmdbError PreconditionFailedBecause(string message) => Of(CmdbErrorKind.PreconditionFailed, message);

    public static CmdbError NotFound { get; } = Of(CmdbErrorKind.NotFound, "Configuration item not found.");

    public static CmdbError Forbidden(string message) => Of(CmdbErrorKind.Forbidden, message);

    public static CmdbError Conflict(string message) => Of(CmdbErrorKind.Conflict, message);

    public static CmdbError Invalid(Dictionary<string, List<string>> errors) =>
        new(CmdbErrorKind.Validation, errors.ToDictionary(e => e.Key, e => e.Value.ToArray(), StringComparer.Ordinal));

    public static CmdbError Invalid(string field, string message) => new(CmdbErrorKind.Validation, new Dictionary<string, string[]> { [field] = [message] });

    internal static CmdbError Of(CmdbErrorKind kind, string message) => new(kind, new Dictionary<string, string[]> { [string.Empty] = [message] });
}

public sealed record CmdbResult<T>(T? Value, CmdbError? Error)
{
    public static implicit operator CmdbResult<T>(CmdbError error) => new(default, error);

    public static implicit operator CmdbResult<T>(T value) => new(value, null);
}
