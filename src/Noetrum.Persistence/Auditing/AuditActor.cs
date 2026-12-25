namespace Noetrum.Persistence.Auditing;

public sealed record AuditActor(string Id, AuditActorKind Kind)
{
    public static AuditActor System { get; } = new("system", AuditActorKind.System);
}

/// <summary>Who is making the current change. The host supplies an HTTP-aware implementation.</summary>
public interface IAuditActorAccessor
{
    AuditActor Current { get; }
}

internal sealed class SystemAuditActorAccessor : IAuditActorAccessor
{
    public AuditActor Current => AuditActor.System;
}
