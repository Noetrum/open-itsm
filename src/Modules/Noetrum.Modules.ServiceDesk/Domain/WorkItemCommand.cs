using System.Text.Json.Nodes;
using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.ServiceDesk.Domain;

/// <summary>
/// A one-click edit for work items of a type and the types derived from it, such as "Escalate to network team" or
/// "Mark as pending vendor". Applying one is an ordinary JSON Merge Patch (and optionally a note) by the person
/// clicking, with their permissions, row-level access, rules and lifecycle, so a command grants nothing.
/// </summary>
[Audited("servicedesk.command")]
public sealed class WorkItemCommand
{
    public const int KeyMaxLength = 63;
    public const int NameMaxLength = 100;
    public const int PatchMaxLength = 4096;
    public const int MaxCount = 200;
    public const int NoteMaxLength = 4000;

    public WorkItemCommand(Guid id, string key, string typeKey, string name, JsonObject patch, int order, DateTimeOffset createdAt)
    {
        Id = id;
        Key = key;
        TypeKey = typeKey;
        Name = name;
        Patch = patch;
        Order = order;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
    }

    public Guid Id { get; private init; }

    public string Key { get; private init; }

    /// <summary>Offered on items of this type and of types derived from it.</summary>
    public string TypeKey { get; private set; }

    public string Name { get; private set; }

    /// <summary>The merge patch to apply: work item fields other than title and description.</summary>
    public JsonObject Patch { get; private set; }

    /// <summary>Position among a type's commands, lowest first.</summary>
    public int Order { get; private set; }

    public bool IsActive { get; set; } = true;

    /// <summary>
    /// A note offered when the action is applied, which the person clicking can edit or clear. It's posted as their
    /// note, so it needs their permission to comment (and, when internal, to read internal notes).
    /// </summary>
    public string? NoteTemplate { get; private set; }

    public NoteVisibility NoteVisibility { get; private set; } = NoteVisibility.Internal;

    public DateTimeOffset CreatedAt { get; private init; }

    public DateTimeOffset UpdatedAt { get; private set; }

    [AuditIgnore]
    public uint Version { get; private set; }

    public void Replace(string typeKey, string name, JsonObject patch, int order, bool isActive, DateTimeOffset now)
    {
        (TypeKey, Name, Patch, Order, IsActive, UpdatedAt) = (typeKey, name, patch, order, isActive, now);
    }

    public void SetNote(string? template, NoteVisibility visibility) => (NoteTemplate, NoteVisibility) = (template, visibility);
}
