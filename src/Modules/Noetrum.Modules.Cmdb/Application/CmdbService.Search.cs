using Noetrum.Expressions;
using Noetrum.Expressions.Queries;
using Noetrum.Modules.Cmdb.Domain;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Persistence;

namespace Noetrum.Modules.Cmdb.Application;

/// <summary>Search text with conditions on fields, such as <c>manufacturer:Apple</c>.</summary>
public sealed partial class CmdbService
{
    /// <summary>What every configuration item can be searched by. Metadata adds the type and each type's own fields.</summary>
    private static readonly SearchField[] CommonSearchFields =
    [
        new("name", SearchFieldKind.Text, "name"),
        new("description", SearchFieldKind.Text, "description"),
        new("status", SearchFieldKind.Choice, ["status"], [.. Enum.GetNames<CiStatus>().Select(s => new SearchChoice(s, s))]),
        new("ownerGroupId", SearchFieldKind.Group, "group", "team", "support group", "owner group", "ownerGroupId"),
        new("externalSource", SearchFieldKind.Text, "source", "external source"),
        new("externalId", SearchFieldKind.Text, "external id"),
        new("createdAt", SearchFieldKind.DateTime, "created", "createdAt"),
        new("updatedAt", SearchFieldKind.DateTime, "updated", "updatedAt"),
        new("lastSeenAt", SearchFieldKind.DateTime, "synced", "last synced", "last seen", "lastSeenAt"),
        new("missingSince", SearchFieldKind.DateTime, "missing", "missing since"),
    ];

    private async Task<(IQueryable<ConfigurationItem>? Items, string? Words, CmdbError? Error)> ApplySearchTextAsync(
        IQueryable<ConfigurationItem> items, string text, CancellationToken cancellationToken)
    {
        try
        {
            var common = CommonSearchFields.SelectMany(f => f.Names).Select(SearchText.Normalize).ToHashSet(StringComparer.Ordinal);

            // An administrator's field can't take over a built-in name, but its "ext." name always works.
            var typed = (await searchFields.ListAsync(BaseFamily.ConfigurationItem, cancellationToken))
                .Select(f => f with { Names = [.. f.Names.Where(n => !common.Contains(SearchText.Normalize(n)))] });
            var parsed = SearchText.Parse(text, [.. CommonSearchFields, .. typed]);
            if (parsed.HasConditions)
            {
                var names = new SearchNames(
                    (await currentPerson.GetAsync(cancellationToken))?.Id,
                    await directory.FindPeopleByNameAsync(parsed.People, cancellationToken),
                    await directory.FindGroupsByNameAsync(parsed.Groups, cancellationToken));
                var zone = (await currentCaller.GetAsync(cancellationToken)).TimeZone;
                var now = timeProvider.GetUtcNow();
                items = items.Where(JsonLogicQueryTranslator.ToPredicate(parsed.ToFilter(names, now, zone), ConfigurationItemFilter.Fields, now));
            }

            return (parsed.Words.Length == 0 ? items : items.WhereMatches(db.Database, parsed.Words), parsed.Words, null);
        }
        catch (JsonLogicException ex)
        {
            return (null, null, CmdbError.Invalid("q", ex.Message));
        }
    }
}
