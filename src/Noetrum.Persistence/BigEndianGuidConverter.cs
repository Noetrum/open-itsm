using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Noetrum.Persistence;

/// <summary>
/// Stores ids as <c>binary(16)</c>, first byte first. SQL Server orders its own <c>uniqueidentifier</c> by the last
/// bytes, but ours are UUIDv7: newer ids must sort after older ones, because lists and paging cursors rely on it.
/// </summary>
internal sealed class BigEndianGuidConverter() : ValueConverter<Guid, byte[]>(id => ToBytes(id), bytes => FromBytes(bytes))
{
    private static byte[] ToBytes(Guid id) => id.ToByteArray(bigEndian: true);

    private static Guid FromBytes(byte[] bytes) => new(bytes, bigEndian: true);
}
