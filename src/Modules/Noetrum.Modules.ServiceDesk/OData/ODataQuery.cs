using System.Globalization;
using Microsoft.AspNetCore.Http;

namespace Noetrum.Modules.ServiceDesk.OData;

/// <summary>The query options of a request to the feed.</summary>
/// <param name="Filter">JSON Logic, ready for the list.</param>
/// <param name="Columns">What to return, in the feed's order.</param>
/// <param name="Selected">Whether <c>$select</c> chose them.</param>
internal sealed record ODataQuery(string? Filter, string? Sort, int? Top, int Skip, string? SkipToken, bool Count, IReadOnlyList<ODataColumn> Columns, bool Selected)
{
    public static ODataQuery Parse(IQueryCollection query)
    {
        string? filter = null, sort = null, skipToken = null;
        int? top = null;
        var (skip, count, selected) = (0, false, false);
        var columns = ODataColumn.All;
        foreach (var (name, values) in query)
        {
            // Anything else isn't OData's: clients may add parameters of their own.
            if (!name.StartsWith('$'))
            {
                continue;
            }

            if (values is not [{ } value])
            {
                throw ODataException.Invalid($"{name} is given more than once.");
            }

            switch (name)
            {
                case "$filter":
                    filter = ODataFilter.ToJsonLogic(value);
                    break;
                case "$orderby":
                    sort = ReadOrder(value);
                    break;
                case "$top":
                    top = ReadNumber(name, value);
                    break;
                case "$skip":
                    skip = ReadNumber(name, value);
                    break;
                case "$skiptoken":
                    skipToken = value;
                    break;
                case "$count" when value is "true" or "false":
                    count = value == "true";
                    break;
                case "$count":
                    throw ODataException.Invalid("$count is true or false.");
                case "$select":
                    (columns, selected) = ReadColumns(value);
                    break;
                case "$format" when value == "json" || value.StartsWith("application/json", StringComparison.Ordinal):
                    break;
                default:
                    throw ODataException.Unsupported($"The feed doesn't support {name}{(name == "$format" ? $"={value}" : "")}.");
            }
        }

        return new ODataQuery(filter, sort, top, skip, skipToken, count, columns, selected);
    }

    private static int ReadNumber(string name, string value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : throw ODataException.Invalid($"{name} must be a whole number, 0 or more.");

    private static string ReadOrder(string value)
    {
        var parts = value.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (value.Contains(',', StringComparison.Ordinal))
        {
            throw ODataException.Unsupported("The feed sorts by one column at a time.");
        }

        if (parts is not ([_] or [_, "asc" or "desc"]))
        {
            throw ODataException.Invalid("$orderby takes a column, optionally followed by asc or desc.");
        }

        var column = ODataColumn.Find(parts[0]);
        var field = column.SortField ?? throw ODataException.Unsupported($"The feed can't be sorted by {column.Name}.");
        return parts is [_, "desc"] ? $"-{field}" : field;
    }

    private static (IReadOnlyList<ODataColumn> Columns, bool Selected) ReadColumns(string value)
    {
        var names = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (names.Length == 0 || names.Contains("*", StringComparer.Ordinal))
        {
            return (ODataColumn.All, false);
        }

        var wanted = names.Select(ODataColumn.Find).ToHashSet();
        return ([.. ODataColumn.All.Where(wanted.Contains)], true);
    }
}
