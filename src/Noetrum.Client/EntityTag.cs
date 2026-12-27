using Microsoft.Kiota.Abstractions;
using Microsoft.Kiota.Http.HttpClientLibrary.Middleware.Options;

namespace Noetrum.Client;

/// <summary>
/// Carries a record's ETag from reading it to changing it, so a change made in between isn't overwritten:
/// <code>
/// var tag = new EntityTag();
/// var item = await client.Api.V1.WorkItems[id].GetAsync(tag.Read);
/// await client.Api.V1.WorkItems[id].PatchAsync(patch, tag.IfMatch);
/// </code>
/// If it did change, the second call throws with status 412.
/// </summary>
public sealed class EntityTag
{
    private HeadersInspectionHandlerOption? _response;

    /// <summary>The ETag of the last response, or null.</summary>
    public string? Value => _response?.ResponseHeaders.TryGetValue("ETag", out var values) == true ? values.FirstOrDefault() : null;

    /// <summary>Remembers the ETag of the response.</summary>
    public void Read<T>(RequestConfiguration<T> request)
        where T : class, new()
    {
        ArgumentNullException.ThrowIfNull(request);
        _response = new HeadersInspectionHandlerOption { InspectResponseHeaders = true };
        request.Options.Add(_response);
    }

    /// <summary>Only makes the change if the record is still as it was read. Remembers the new ETag, for the next change.</summary>
    /// <exception cref="InvalidOperationException">Nothing with an ETag has been read yet.</exception>
    public void IfMatch<T>(RequestConfiguration<T> request)
        where T : class, new()
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Value is not { } value)
        {
            throw new InvalidOperationException("Read the record first, passing this tag's Read, to know which version is being changed.");
        }

        request.Headers.Add("If-Match", value);
        Read(request);
    }
}
