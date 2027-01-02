using System.Text.Json.Nodes;
using Noetrum.SharedKernel.Auditing;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.Metadata.Domain;

/// <summary>
/// An admin-managed list of values (statuses, categories, close codes, ...). Values are identified by a
/// stable key and shown by their label, so relabelling never touches stored records. Values are never
/// removed, only deactivated, so records that already use one stay valid.
/// </summary>
[Audited("metadata.value_list")]
public sealed class ValueList
{
    public ValueList(Guid id, string key, string name)
    {
        Id = id;
        Key = key;
        Name = name;
    }

    public Guid Id { get; private init; }

    public string Key { get; private set; }

    public string Name { get; set; }

    public string? Description { get; set; }

    /// <summary>Changes the key. Callers move every field and lifecycle that refers to the old key in the same save.</summary>
    public void Rename(string key) => Key = key;

    public List<ValueListItem> Items { get; init; } = [];

    /// <summary>Concurrency token (Postgres <c>xmin</c>), exposed as the list's ETag.</summary>
    [AuditIgnore]
    public ulong Version { get; private set; }
}

[Audited("metadata.value_list_item")]
public sealed class ValueListItem
{
    public ValueListItem(Guid id, Guid listId, string key, string label)
    {
        Id = id;
        ListId = listId;
        Key = key;
        Label = label;
    }

    public Guid Id { get; private init; }

    public Guid ListId { get; private init; }

    public string Key { get; private init; }

    public string Label { get; set; }

    /// <summary>Language to the label in it, e.g. <c>{"de": "Hoch"}</c>; null without translations.</summary>
    public JsonObject? Translations { get; set; }

    public int SortOrder { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>Required for values of a list used as a lifecycle's statuses.</summary>
    public StateCategory? StateCategory { get; set; }

    /// <summary>The key of the value this one belongs under in another list, e.g. a subcategory's category.</summary>
    public string? ParentKey { get; set; }
}
