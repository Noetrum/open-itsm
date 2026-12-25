using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.ServiceDesk.Contracts;

/// <summary>
/// Public event catalog for work items. Payloads carry ids and field names, not record content.
/// <c>cause</c> is set when automation made the change (see <see cref="EventCause"/>).
/// </summary>
public static class WorkItemEvents
{
    public const string Created = "workitem.created";
    public const string Updated = "workitem.updated";
    public const string StateChanged = "workitem.state_changed";

    public static IReadOnlyList<string> All { get; } = [Created, Updated, StateChanged];

    public sealed record CreatedPayload(Guid Id, string TypeKey, string CoreTypeKey, EventCause? Cause = null);

    public sealed record UpdatedPayload(Guid Id, string TypeKey, IReadOnlyList<string> ChangedFields, EventCause? Cause = null);

    /// <param name="TypeKey">Null only in events recorded before it was added.</param>
    public sealed record StateChangedPayload(Guid Id, string FromStatus, string ToStatus, string StateCategory, EventCause? Cause = null, string? TypeKey = null);
}
