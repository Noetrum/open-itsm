using System.Globalization;
using System.Text;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>Work items as CSV (RFC 4180), safe to open in a spreadsheet.</summary>
public static class WorkItemCsv
{
    private static readonly string[] Header =
        ["Number", "Type", "Title", "Status", "State", "Priority", "Requester", "Assignment group", "Assignee", "Created", "Updated", "Resolved", "Closed"];

    public static string Write(IEnumerable<WorkItemDto> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var csv = new StringBuilder();
        AppendRow(csv, Header);
        foreach (var w in items)
        {
            AppendRow(csv,
            [
                w.Number,
                w.TypeKey,
                w.Title,
                w.StatusLabel,
                w.StateCategory.ToString(),
                w.Priority.ToString(CultureInfo.InvariantCulture),
                w.Requester.DisplayName,
                w.AssignmentGroup?.Name ?? string.Empty,
                w.Assignee?.DisplayName ?? string.Empty,
                Time(w.CreatedAt),
                Time(w.UpdatedAt),
                Time(w.ResolvedAt),
                Time(w.ClosedAt),
            ]);
        }

        return csv.ToString();
    }

    private static string Time(DateTimeOffset? at) => at?.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture) ?? string.Empty;

    private static void AppendRow(StringBuilder csv, IEnumerable<string> fields)
    {
        csv.AppendJoin(',', fields.Select(Field));
        csv.Append("\r\n");
    }

    /// <summary>
    /// Quotes a field when needed. Text a spreadsheet would run as a formula (starting with =, +, -, @, tab or
    /// carriage return) gets a leading apostrophe, so a title like <c>=HYPERLINK(...)</c> stays text.
    /// </summary>
    internal static string Field(string value)
    {
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            value = "'" + value;
        }

        return value.AsSpan().IndexOfAny(",\"\r\n") >= 0 ? $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : value;
    }
}
