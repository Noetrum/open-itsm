namespace Noetrum.Modules.ServiceDesk.Domain;

/// <summary>Public event catalog for work items. Payloads carry ids and field names, not record content.</summary>
public static class WorkItemEvents
{
    public const string Created = "workitem.created";
    public const string Updated = "workitem.updated";
    public const string StateChanged = "workitem.state_changed";

    public sealed record CreatedPayload(Guid Id, string TypeKey, string CoreTypeKey);

    public sealed record UpdatedPayload(Guid Id, string TypeKey, IReadOnlyList<string> ChangedFields);

    public sealed record StateChangedPayload(Guid Id, string FromStatus, string ToStatus, string StateCategory);
}
