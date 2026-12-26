using Noetrum.Modules.Metadata.Domain;
using Noetrum.Modules.Metadata.Validation;

namespace Noetrum.Modules.Metadata.Application;

internal sealed class TypeCatalog(TypeRegistry registry) : ITypeCatalog
{
    public async Task<IReadOnlyList<TypeSchemaInfo>> ListTypesAsync(CancellationToken cancellationToken)
    {
        var hierarchy = await registry.GetAsync(cancellationToken);
        return [.. hierarchy.Types.Select(node =>
        {
            var lineage = hierarchy.Lineage(node.Key);
            var coreTypeKey = lineage.Last(key => hierarchy.TryGet(key, out var ancestor) && ancestor.IsCore);
            return new TypeSchemaInfo(node.Key, node.Name, node.Family, node.IsAbstract, lineage, coreTypeKey);
        })];
    }

    public async Task<IReadOnlyList<FieldSchemaInfo>?> GetFieldsAsync(string typeKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(typeKey);
        var hierarchy = await registry.GetAsync(cancellationToken);
        if (!hierarchy.TryResolve(typeKey, out var resolved))
        {
            return null;
        }

        return [.. resolved.Fields.Select(f => new FieldSchemaInfo(
            f.Key,
            f.Label,
            f.Description,
            f.FieldType.ToString(),
            f.TypeKey,
            f.IsRequired,
            f.RequiredWhen is not null,
            f.FieldType switch
            {
                FieldType.Text => f.MaxLength ?? RecordValidator.DefaultTextMaxLength,
                FieldType.LongText => f.MaxLength ?? RecordValidator.DefaultLongTextMaxLength,
                _ => null,
            },
            f.FieldType is FieldType.Choice or FieldType.MultiChoice ? [.. resolved.ChoicesFor(f).Where(c => c.IsActive).Select(c => c.Key)] : [],
            f.ReferenceTypeKey))];
    }

    public async Task<IReadOnlyList<string>?> GetCoreChoicesAsync(string typeKey, string path, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(typeKey);
        ArgumentNullException.ThrowIfNull(path);
        var hierarchy = await registry.GetAsync(cancellationToken);
        if (!hierarchy.TryResolve(typeKey, out var resolved)
            || resolved.CoreFields.FirstOrDefault(f => f.Path == path && f.Kind == CoreFieldKind.Choice) is not { } field)
        {
            return null;
        }

        return [.. resolved.ChoicesFor(field).Where(c => c.IsActive).Select(c => c.Key)];
    }
}
