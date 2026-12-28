using Noetrum.SharedKernel.Domain;

namespace Noetrum.SharedKernel.Tests;

public sealed class OrderedIdsTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);

    private static string Bytes(Guid id) => Convert.ToHexString(id.ToByteArray(bigEndian: true));

    [Fact]
    public void Ids_from_the_same_millisecond_still_increase()
    {
        var ids = Enumerable.Range(0, 1000).Select(_ => OrderedIds.Next(At)).ToList();

        for (var i = 1; i < ids.Count; i++)
        {
            Assert.True(ids[i].CompareTo(ids[i - 1]) > 0);
            Assert.True(string.CompareOrdinal(Bytes(ids[i]), Bytes(ids[i - 1])) > 0, "Postgres compares uuids bytewise.");
        }

        Assert.All(ids, id => Assert.Equal(7, id.Version));
        Assert.All(ids, id => Assert.Equal(0b1000, id.Variant & 0b1100));
    }

    [Fact]
    public void A_clock_that_goes_back_doesnt_reorder_ids()
    {
        var later = OrderedIds.Next(At.AddSeconds(1));
        Assert.True(OrderedIds.Next(At).CompareTo(later) > 0);
    }

    [Theory]
    [InlineData("0190f0a0-0000-7000-8000-000000000001", "0190f0a0-0000-7000-8000-000000000002")]
    [InlineData("0190f0a0-0000-7000-bfff-ffffffffffff", "0190f0a0-0000-7001-8000-000000000000")]
    [InlineData("0190f0a0-0000-7fff-bfff-ffffffffffff", "0190f0a0-0001-7000-8000-000000000000")]
    public void The_next_id_carries_over_the_version_and_variant_bits(string previous, string expected)
    {
        Assert.Equal(Guid.Parse(expected), OrderedIds.After(Guid.Parse(previous)));
    }

    [Fact]
    public void Reserved_ids_are_never_handed_out_again()
    {
        // A clock behind the last id makes every following id consecutive, the case where blocks could overlap.
        OrderedIds.Next(At.AddHours(1));
        var ids = new List<Guid>();
        for (var i = 0; i < 100; i++)
        {
            var first = OrderedIds.Reserve(At, 5);
            ids.AddRange(Enumerable.Range(0, 5).Select(n => OrderedIds.Offset(first, n)));
            ids.Add(OrderedIds.Next(At));
        }

        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.Equal(ids.Order(), ids);
    }

    [Fact]
    public void An_empty_reservation_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => OrderedIds.Reserve(At, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => OrderedIds.Offset(Guid.CreateVersion7(At), -1));
    }
}
