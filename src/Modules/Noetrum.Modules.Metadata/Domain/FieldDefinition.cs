using System.Text.Json.Nodes;
using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.Metadata.Domain;

/// <summary>An extension field stored under <c>ext.{Key}</c> on records of the type and all its descendants.</summary>
[Audited("metadata.field")]
public sealed class FieldDefinition
{
    public FieldDefinition(Guid id, string typeKey, string key, string label, FieldType fieldType)
    {
        Id = id;
        TypeKey = typeKey;
        Key = key;
        Label = label;
        FieldType = fieldType;
    }

    public Guid Id { get; private init; }

    public string TypeKey { get; private init; }

    public string Key { get; private init; }

    public string Label { get; set; }

    public string? Description { get; set; }

    /// <summary>Language to the label, help text and options in it, e.g. <c>{"de": {"label": "Kostenstelle"}}</c>; null without translations.</summary>
    public JsonObject? Translations { get; set; }

    public FieldType FieldType { get; private init; }

    public bool IsRequired { get; set; }

    /// <summary>JSON Logic condition; when truthy the field is required.</summary>
    public JsonObject? RequiredWhen { get; set; }

    /// <summary>Allowed values for <see cref="FieldType.Choice"/> and <see cref="FieldType.MultiChoice"/>.</summary>
    public List<string> Options { get; set; } = [];

    /// <summary>Value list supplying the options of a choice field, instead of <see cref="Options"/>.</summary>
    public string? ListKey { get; set; }

    /// <summary>Target type for <see cref="FieldType.Reference"/>.</summary>
    public string? ReferenceTypeKey { get; set; }

    public int? MaxLength { get; set; }

    /// <summary>Requests a database index on this field (created by a controlled maintenance job).</summary>
    public bool IsIndexed { get; set; }

    public int SortOrder { get; set; }

    /// <summary>Concurrency token (Postgres <c>xmin</c>), exposed as the field's ETag.</summary>
    [AuditIgnore]
    public ulong Version { get; private set; }
}
