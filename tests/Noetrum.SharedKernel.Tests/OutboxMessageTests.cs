using Microsoft.Extensions.Time.Testing;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.SharedKernel.Tests;

public sealed class OutboxMessageTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 24, 9, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan BaseDelay = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan MaxDelay = TimeSpan.FromMinutes(5);

    private static OutboxMessage NewMessage() => new(Guid.NewGuid(), "workitem.created", "{}", Start);

    [Fact]
    public void Failures_back_off_exponentially_up_to_the_cap()
    {
        var time = new FakeTimeProvider(Start);
        var message = NewMessage();

        var delays = new List<TimeSpan>();
        for (var i = 0; i < 7; i++)
        {
            message.MarkFailed("smtp unavailable", time, BaseDelay, MaxDelay);
            delays.Add(message.NextAttemptAt!.Value - Start);
        }

        Assert.Equal(
            [10, 20, 40, 80, 160, 300, 300],
            delays.Select(d => d.TotalSeconds));
        Assert.Equal(7, message.Attempts);
        Assert.Equal("smtp unavailable", message.LastError);
        Assert.False(message.IsProcessed);
    }

    [Fact]
    public void Processing_clears_failure_state()
    {
        var time = new FakeTimeProvider(Start);
        var message = NewMessage();
        message.MarkFailed("timeout", time, BaseDelay, MaxDelay);

        time.Advance(TimeSpan.FromSeconds(30));
        message.MarkProcessed(time);

        Assert.True(message.IsProcessed);
        Assert.Equal(Start.AddSeconds(30), message.ProcessedAt);
        Assert.Null(message.LastError);
        Assert.Null(message.NextAttemptAt);
        Assert.Equal(2, message.Attempts);
    }

    [Fact]
    public void Very_many_failures_do_not_overflow()
    {
        var time = new FakeTimeProvider(Start);
        var message = NewMessage();

        for (var i = 0; i < 100; i++)
        {
            message.MarkFailed("down", time, BaseDelay, MaxDelay);
        }

        Assert.Equal(Start + MaxDelay, message.NextAttemptAt);
    }
}
