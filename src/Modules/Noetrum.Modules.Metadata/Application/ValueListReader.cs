namespace Noetrum.Modules.Metadata.Application;

internal sealed class ValueListReader(TypeRegistry registry) : IValueListReader
{
    public async Task<IReadOnlyList<ListValueInfo>?> GetValuesAsync(string listKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(listKey);
        var hierarchy = await registry.GetAsync(cancellationToken);
        return hierarchy.TryGetList(listKey, out var list) ? [.. list.Values.Select(v => new ListValueInfo(v.Key, v.Label, v.IsActive))] : null;
    }
}
