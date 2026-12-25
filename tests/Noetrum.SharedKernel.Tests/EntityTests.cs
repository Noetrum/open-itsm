using Noetrum.SharedKernel.Domain;

namespace Noetrum.SharedKernel.Tests;

public sealed class EntityTests
{
    private sealed record Happened(DateTimeOffset OccurredAt) : IDomainEvent;

    private sealed class Thing(Guid id) : Entity<Guid>(id)
    {
        public void DoIt(DateTimeOffset at) => Raise(new Happened(at));
    }

    [Fact]
    public void Raised_events_are_collected_until_cleared()
    {
        var thing = new Thing(Guid.NewGuid());
        var at = new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero);

        thing.DoIt(at);
        thing.DoIt(at);

        Assert.Equal(2, thing.DomainEvents.Count);

        thing.ClearDomainEvents();

        Assert.Empty(thing.DomainEvents);
    }
}
