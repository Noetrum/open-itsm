using System.Text.Json.Nodes;

namespace Noetrum.Persistence.BulkRuns;

/// <summary>One bulk update, or one command run on many items, kept so it can be undone.</summary>
/// <param name="name">What people see it as: the command's name, or "Bulk update".</param>
/// <param name="startedById">Null when an integration ran it.</param>
public sealed class BulkRun(Guid id, string name, Guid? startedById, DateTimeOffset startedAt)
{
    public const int NameMaxLength = 200;

    public Guid Id { get; private set; } = id;

    public string Name { get; private set; } = name;

    public Guid? StartedById { get; private set; } = startedById;

    public DateTimeOffset StartedAt { get; private set; } = startedAt;
}

/// <summary>What a run changed on one item, including what rules changed along with it. Saved with the change itself.</summary>
public sealed class BulkRunChange(Guid id, Guid runId, Guid itemId, JsonObject before, JsonObject after)
{
    public Guid Id { get; private set; } = id;

    public Guid RunId { get; private set; } = runId;

    public Guid ItemId { get; private set; } = itemId;

    /// <summary>The changed fields as they were, by path (<c>priority</c>, <c>ext.rack</c>).</summary>
    public JsonObject Before { get; private set; } = before;

    /// <summary>The same fields as the run left them.</summary>
    public JsonObject After { get; private set; } = after;

    public DateTimeOffset? UndoneAt { get; private set; }

    public Guid? UndoneById { get; private set; }

    public void MarkUndone(Guid? personId, DateTimeOffset now)
    {
        UndoneAt = now;
        UndoneById = personId;
    }
}

/// <param name="StartedBy">The person's name; null when an integration ran it.</param>
/// <param name="IsMine">Whether you ran it.</param>
/// <param name="Changed">How many items it changed.</param>
/// <param name="Undone">How many of those have been undone.</param>
public sealed record BulkRunDto(Guid Id, string Name, DateTimeOffset StartedAt, string? StartedBy, bool IsMine, int Changed, int Undone);

/// <summary>A run with its counts, before its person's name is looked up.</summary>
public sealed record BulkRunRow(Guid Id, string Name, DateTimeOffset StartedAt, Guid? StartedById, int Changed, int Undone)
{
    public BulkRunDto ToDto(Guid? me, string? startedBy) =>
        new(Id, Name, StartedAt, StartedById is null ? null : startedBy ?? "Unknown person", StartedById is { } by && by == me, Changed, Undone);
}
