namespace Noetrum.IntegrationTests;

/// <summary>
/// Test classes that dispatch the shared outbox. A dispatch handles every pending message in the database, other
/// classes' too, so running these side by side would let one class's dispatcher process another's events mid-test.
/// </summary>
[CollectionDefinition(Name)]
public sealed class OutboxTestGroup
{
    public const string Name = "Outbox dispatchers";
}
