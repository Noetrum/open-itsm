namespace Noetrum.SharedKernel.Domain;

/// <summary>Something that happened in a module that other modules (or integrations) may react to.</summary>
public interface IDomainEvent
{
    DateTimeOffset OccurredAt { get; }
}
