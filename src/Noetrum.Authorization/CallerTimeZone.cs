using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;

namespace Noetrum.Authorization;

/// <summary>
/// The time zone a request's dates are in, from its <see cref="HeaderName"/> header: an IANA id such as <c>Europe/London</c>,
/// which browsers know. Without one, or with one this server doesn't know, dates are in UTC.
/// </summary>
internal static partial class CallerTimeZone
{
    public const string HeaderName = "X-Time-Zone";

    private const int MaxLength = 64;

    // Holds only zones that exist, so requests can't make it grow.
    private static readonly ConcurrentDictionary<string, TimeZoneInfo> Known = new(StringComparer.Ordinal);

    public static TimeZoneInfo Of(HttpRequest request) => TryFind(request.Headers[HeaderName].ToString(), out var zone) ? zone : TimeZoneInfo.Utc;

    internal static bool TryFind(string id, [NotNullWhen(true)] out TimeZoneInfo? zone)
    {
        // Linux looks ids up as file names, so nothing that could leave the time zone folder gets that far.
        if (id.Length is 0 or > MaxLength || !IanaId().IsMatch(id))
        {
            zone = null;
            return false;
        }

        if (Known.TryGetValue(id, out zone))
        {
            return true;
        }

        if (!TimeZoneInfo.TryFindSystemTimeZoneById(id, out zone))
        {
            return false;
        }

        Known.TryAdd(id, zone);
        return true;
    }

    [GeneratedRegex(@"\A[A-Za-z][A-Za-z0-9_+-]*(?:/[A-Za-z0-9_+-]+){0,2}\z", RegexOptions.CultureInvariant)]
    private static partial Regex IanaId();
}
