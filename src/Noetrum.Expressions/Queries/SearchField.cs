namespace Noetrum.Expressions.Queries;

/// <summary>How a field's values are written in a search.</summary>
public enum SearchFieldKind
{
    /// <summary>Matches when the field contains the text, whatever its case; <c>=</c> asks for the whole value.</summary>
    Text,

    /// <summary>One of the field's choices, by key or label.</summary>
    Choice,

    /// <summary>A field holding several of its choices.</summary>
    MultiChoice,

    /// <summary>A number, or the label of a level that has one.</summary>
    Number,
    Boolean,

    /// <summary>A calendar date.</summary>
    Date,

    /// <summary>A moment. Dates in a search are whole days where the searcher is.</summary>
    DateTime,

    /// <summary>A person, by (part of) their name, or <c>me</c>.</summary>
    Person,

    /// <summary>A group, by (part of) its name, or its key.</summary>
    Group,
}

/// <param name="Values">What the field holds when it has this choice; several for a choice that covers others, such as a type.</param>
public sealed record SearchChoice(string Key, string Label, IReadOnlyList<string> Values)
{
    public SearchChoice(string key, string label)
        : this(key, label, [key])
    {
    }
}

/// <summary>A field people can search by name, as in <c>manufacturer:Apple</c>.</summary>
/// <param name="Path">Where a filter finds it.</param>
/// <param name="Names">What people may call it. Case, spaces, hyphens and underscores don't matter.</param>
public sealed record SearchField(string Path, SearchFieldKind Kind, IReadOnlyList<string> Names, IReadOnlyList<SearchChoice> Choices)
{
    public SearchField(string path, SearchFieldKind kind, params string[] names)
        : this(path, kind, names, [])
    {
    }

    /// <summary>
    /// For a person or group field whose names the caller may not see: only ids, and <c>me</c> for a person, can be searched for. Otherwise trying one letter
    /// after another would spell out the name.
    /// </summary>
    public bool HidesNames { get; init; }
}

/// <summary>Whom the names in a search stand for. Names are looked up as they were written.</summary>
/// <param name="MaxMatches">A name that stands for more than this many is refused, since a list cut short would find the wrong records.</param>
public sealed record SearchNames(Guid? Me, IReadOnlyDictionary<string, IReadOnlyList<Guid>> People, IReadOnlyDictionary<string, IReadOnlyList<Guid>> Groups, int MaxMatches)
{
    public static SearchNames None { get; } = new(null, new Dictionary<string, IReadOnlyList<Guid>>(), new Dictionary<string, IReadOnlyList<Guid>>(), 0);
}
