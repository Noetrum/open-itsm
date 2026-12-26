namespace Noetrum.Persistence.Auditing;

/// <param name="Via">The channel the change came through when it wasn't the API, e.g. <c>email:desk</c> (mailbox key).</param>
/// <param name="ViaReference">What in that channel caused it, e.g. the email intake record's message key.</param>
public sealed record AuditActor(string Id, AuditActorKind Kind, string? Via = null, string? ViaReference = null)
{
    public const int ViaMaxLength = 100;
    public const int ViaReferenceMaxLength = 200;

    public static AuditActor System { get; } = new("system", AuditActorKind.System);

    public static AuditActor Automation(string ruleKey) => new($"automation:{ruleKey}", AuditActorKind.Automation);
}

/// <summary>
/// Attributes changes saved inside a scope to a specific actor, overriding <see cref="IAuditActorAccessor"/>.
/// Background work (such as automation) uses it so its changes aren't recorded as plain "system". The
/// override flows with the async call, so concurrent work in other scopes is unaffected.
/// </summary>
public static class AuditActorScope
{
    private static readonly AsyncLocal<AuditActor?> Override = new();

    public static AuditActor? Current => Override.Value;

    public static IDisposable Begin(AuditActor actor)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var previous = Override.Value;
        Override.Value = actor;
        return new Restore(previous);
    }

    private sealed class Restore(AuditActor? previous) : IDisposable
    {
        public void Dispose() => Override.Value = previous;
    }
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
