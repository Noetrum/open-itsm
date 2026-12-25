namespace Noetrum.SharedKernel.Outbox;

/// <summary>Adds events to the outbox as part of the caller's unit of work (no I/O until save).</summary>
public interface IOutboxWriter
{
    void Enqueue(string type, object payload);
}
