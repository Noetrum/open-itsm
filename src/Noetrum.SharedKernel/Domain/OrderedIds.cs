namespace Noetrum.SharedKernel.Domain;

/// <summary>
/// UUIDv7 ids that increase strictly within this process, for rows whose id is also their order (audit entries,
/// outbox events). Plain <see cref="Guid.CreateVersion7(DateTimeOffset)"/> fills everything after the millisecond
/// with random bits, so two ids from the same millisecond sort randomly; here a later id is always greater
/// (RFC 9562 §6.2, method 3: when the clock hasn't moved on, the previous id plus one).
/// </summary>
public static class OrderedIds
{
    private static readonly Lock Gate = new();
    private static UInt128 _last;

    // The version nibble (bits 76-79) and the variant (bits 62-63) must survive the increment.
    private static readonly UInt128 FixedBits = ((UInt128)0xF << 76) | ((UInt128)0x3 << 62);

    public static Guid Next(DateTimeOffset at)
    {
        var candidate = ToNumber(Guid.CreateVersion7(at));
        lock (Gate)
        {
            if (candidate <= _last)
            {
                candidate = Increment(_last);
            }

            _last = candidate;
        }

        return FromNumber(candidate);
    }

    /// <summary>The smallest UUIDv7 greater than <paramref name="previous"/>: one more in its random bits.</summary>
    public static Guid After(Guid previous) => FromNumber(Increment(ToNumber(previous)));

    // Adds one to the random bits only, carrying across the fixed version and variant bits.
    private static UInt128 Increment(UInt128 value)
    {
        var fixedPart = value & FixedBits;
        var free = Compact(value & ~FixedBits) + 1;
        return Expand(free) | fixedPart;
    }

    // Packs the 122 non-fixed bits together (low 62 bits, then 12 bits, then the 48-bit timestamp) so +1 carries correctly.
    private static UInt128 Compact(UInt128 v) =>
        (v & (((UInt128)1 << 62) - 1))
        | (((v >> 64) & 0xFFF) << 62)
        | ((v >> 80) << 74);

    private static UInt128 Expand(UInt128 c) =>
        (c & (((UInt128)1 << 62) - 1))
        | (((c >> 62) & 0xFFF) << 64)
        | ((c >> 74) << 80);

    private static UInt128 ToNumber(Guid id)
    {
        Span<byte> bytes = stackalloc byte[16];
        id.TryWriteBytes(bytes, bigEndian: true, out _);
        return System.Buffers.Binary.BinaryPrimitives.ReadUInt128BigEndian(bytes);
    }

    private static Guid FromNumber(UInt128 value)
    {
        Span<byte> bytes = stackalloc byte[16];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt128BigEndian(bytes, value);
        return new Guid(bytes, bigEndian: true);
    }
}
