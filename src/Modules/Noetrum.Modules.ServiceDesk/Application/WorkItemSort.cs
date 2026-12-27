using System.Buffers.Text;
using System.Globalization;
using System.Text.Json;
using Noetrum.Modules.ServiceDesk.Domain;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>
/// The order of the work item list and the cursor that continues it. The cursor holds the last item's sort value as
/// well as its id, so a page starts where the previous one ended even if that item has changed since. Items with the
/// same value are newest first, whichever way the list is sorted.
/// </summary>
internal sealed record WorkItemSort(string Field, bool Descending)
{
    /// <summary>Longer than any cursor this class writes: a title is the longest value, and JSON may escape every character.</summary>
    private const int CursorMaxLength = 8192;

    /// <summary>Newest first. UUIDv7 ids sort by creation time.</summary>
    public static readonly WorkItemSort Default = new("createdAt", Descending: true);

    public static readonly IReadOnlyList<string> Fields = ["createdAt", "number", "priority", "title", "typeKey", "updatedAt"];

    private sealed record CursorData(string Sort, string Value, Guid Id);

    public override string ToString() => Descending ? $"-{Field}" : Field;

    /// <summary>Reads <c>field</c> (ascending) or <c>-field</c> (descending); nothing means <see cref="Default"/>.</summary>
    public static bool TryParse(string? text, out WorkItemSort sort)
    {
        sort = Default;
        if (string.IsNullOrEmpty(text))
        {
            return true;
        }

        var descending = text[0] == '-';
        var field = descending ? text[1..] : text;
        if (!Fields.Contains(field, StringComparer.Ordinal))
        {
            return false;
        }

        sort = new WorkItemSort(field, descending);
        return true;
    }

    public IQueryable<WorkItem> Order(IQueryable<WorkItem> items) => (Field, Descending) switch
    {
        ("number", false) => items.OrderBy(w => w.Number).ThenByDescending(w => w.Id),
        ("number", true) => items.OrderByDescending(w => w.Number).ThenByDescending(w => w.Id),
        ("priority", false) => items.OrderBy(w => w.Priority).ThenByDescending(w => w.Id),
        ("priority", true) => items.OrderByDescending(w => w.Priority).ThenByDescending(w => w.Id),
        ("title", false) => items.OrderBy(w => w.Title).ThenByDescending(w => w.Id),
        ("title", true) => items.OrderByDescending(w => w.Title).ThenByDescending(w => w.Id),
        ("typeKey", false) => items.OrderBy(w => w.TypeKey).ThenByDescending(w => w.Id),
        ("typeKey", true) => items.OrderByDescending(w => w.TypeKey).ThenByDescending(w => w.Id),
        ("updatedAt", false) => items.OrderBy(w => w.UpdatedAt).ThenByDescending(w => w.Id),
        ("updatedAt", true) => items.OrderByDescending(w => w.UpdatedAt).ThenByDescending(w => w.Id),
        (_, false) => items.OrderBy(w => w.Id),
        _ => items.OrderByDescending(w => w.Id),
    };

    /// <summary>A cursor for the page after <paramref name="last"/>.</summary>
    public string CursorAfter(WorkItem last)
    {
        var value = Field switch
        {
            "number" => last.Number.ToString(CultureInfo.InvariantCulture),
            "priority" => last.Priority.ToString(CultureInfo.InvariantCulture),
            "title" => last.Title,
            "typeKey" => last.TypeKey,
            "updatedAt" => last.UpdatedAt.UtcTicks.ToString(CultureInfo.InvariantCulture),
            _ => "",
        };
        return Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(new CursorData(ToString(), value, last.Id)));
    }

    /// <summary>The items after the cursor, or <c>null</c> when it isn't one this order produced.</summary>
    public IQueryable<WorkItem>? After(IQueryable<WorkItem> items, string cursor)
    {
        if (Decode(cursor) is not { } data)
        {
            return null;
        }

        var (id, text) = (data.Id, data.Value);
        switch (Field)
        {
            case "title":
                return Descending
                    ? items.Where(w => w.Title.CompareTo(text) < 0 || (w.Title == text && w.Id.CompareTo(id) < 0))
                    : items.Where(w => w.Title.CompareTo(text) > 0 || (w.Title == text && w.Id.CompareTo(id) < 0));
            case "typeKey":
                return Descending
                    ? items.Where(w => w.TypeKey.CompareTo(text) < 0 || (w.TypeKey == text && w.Id.CompareTo(id) < 0))
                    : items.Where(w => w.TypeKey.CompareTo(text) > 0 || (w.TypeKey == text && w.Id.CompareTo(id) < 0));
            case "createdAt":
                return Descending ? items.Where(w => w.Id.CompareTo(id) < 0) : items.Where(w => w.Id.CompareTo(id) > 0);
        }

        if (!long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number))
        {
            return null;
        }

        switch (Field)
        {
            case "number":
                return Descending
                    ? items.Where(w => w.Number < number || (w.Number == number && w.Id.CompareTo(id) < 0))
                    : items.Where(w => w.Number > number || (w.Number == number && w.Id.CompareTo(id) < 0));
            case "priority":
                return Descending
                    ? items.Where(w => w.Priority < number || (w.Priority == number && w.Id.CompareTo(id) < 0))
                    : items.Where(w => w.Priority > number || (w.Priority == number && w.Id.CompareTo(id) < 0));
            default:
                if (number < DateTimeOffset.MinValue.Ticks || number > DateTimeOffset.MaxValue.Ticks)
                {
                    return null;
                }

                var time = new DateTimeOffset(number, TimeSpan.Zero);
                return Descending
                    ? items.Where(w => w.UpdatedAt < time || (w.UpdatedAt == time && w.Id.CompareTo(id) < 0))
                    : items.Where(w => w.UpdatedAt > time || (w.UpdatedAt == time && w.Id.CompareTo(id) < 0));
        }
    }

    private CursorData? Decode(string cursor)
    {
        if (cursor.Length > CursorMaxLength || !Base64Url.IsValid(cursor))
        {
            return null;
        }

        try
        {
            var data = JsonSerializer.Deserialize<CursorData>(Base64Url.DecodeFromChars(cursor));

            // Postgres rejects NUL in text.
            return data is { Sort: not null, Value: not null } && data.Sort == ToString() && !data.Value.Contains('\0', StringComparison.Ordinal) ? data : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
