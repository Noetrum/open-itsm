using System.Text.Json.Nodes;

namespace Noetrum.Modules.Integrations.Domain;

/// <summary>
/// A public event, kept for the pull feed (<c>GET /api/v1/events</c>) and as the source of webhook payloads.
/// Its id is the outbox message id, so recording it again on a retry is a no-op. Only thin data is kept:
/// ids, types, statuses and changed field names, never field values.
/// </summary>
public sealed class PublishedEvent(Guid id, string type, string subject, DateTimeOffset occurredAt, DateTimeOffset recordedAt, JsonObject data)
{
    public Guid Id { get; private init; } = id;

    /// <summary>Feed position, assigned by the database. Cursors are built from it.</summary>
    public long Sequence { get; private init; }

    public string Type { get; private init; } = type;

    /// <summary>The CloudEvents subject, e.g. <c>workitems/0197…</c>.</summary>
    public string Subject { get; private init; } = subject;

    public DateTimeOffset OccurredAt { get; private init; } = occurredAt;

    public DateTimeOffset RecordedAt { get; private init; } = recordedAt;

    public JsonObject Data { get; private init; } = data;
}
