using Microsoft.AspNetCore.Http;

namespace Noetrum.Modules.ServiceDesk.OData;

/// <summary>A query that can't be answered, with the status OData prescribes. Caught by the endpoints.</summary>
internal sealed class ODataException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;

    public static ODataException Invalid(string message) => new(StatusCodes.Status400BadRequest, message);

    /// <summary>Valid OData that this feed doesn't do.</summary>
    public static ODataException Unsupported(string message) => new(StatusCodes.Status501NotImplemented, message);
}
