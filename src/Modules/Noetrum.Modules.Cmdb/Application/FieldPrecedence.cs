using System.Text.Json;
using System.Text.Json.Nodes;
using Noetrum.Modules.Cmdb.Domain;

namespace Noetrum.Modules.Cmdb.Application;

/// <summary>
/// Decides, field by field, whether an integration may change an item others change too. A field belongs to whoever set
/// it last; only the same or a higher source may replace the value, unless its owner no longer syncs the item.
/// With one integration and no declared order every write is allowed, so a sync overwrites people's edits.
/// </summary>
/// <param name="order">The type's declared order, highest first; empty when there is none.</param>
internal sealed class FieldPrecedence(ConfigurationItem item, IReadOnlyList<string> order)
{
    public const string Name = "name";
    public const string Description = "description";
    public const string Status = "status";
    public const string OwnerGroup = "ownerGroupId";
    private const string ExtPrefix = "ext.";

    public static string Ext(string key) => ExtPrefix + key;

    /// <param name="Request">What the item should become: the request, with the fields the writer may not change put back.</param>
    /// <param name="FieldSources">Who holds each field afterwards.</param>
    /// <param name="Withheld">The fields put back.</param>
    internal sealed record Resolution(UpdateConfigurationItemRequest Request, JsonObject FieldSources, IReadOnlyList<string> Withheld);

    /// <param name="writer"><see cref="SourcePrecedence.People"/> or <c>client:&lt;client id&gt;</c>.</param>
    /// <param name="sent">The fields the writer sent (it holds no others afterwards); null when it sent the whole item.</param>
    /// <param name="bySync">A sync owns what it sends even when it's unchanged; any other edit owns only what it changes.</param>
    public Resolution Resolve(UpdateConfigurationItemRequest wanted, string writer, IReadOnlySet<string>? sent, bool bySync)
    {
        var holders = item.FieldSources.DeepClone().AsObject();
        var withheld = new List<string>();
        bool Sent(string field) => sent?.Contains(field) ?? true;

        // True when the wanted value stands; false when the current one is put back.
        bool Settle(string field, bool same, bool blank)
        {
            if (!Sent(field) || (same && blank))
            {
                return true;
            }

            if (writer != SourcePrecedence.People && !(blank ? MayClear(field, writer) : MayWrite(field, writer)))
            {
                if (!same)
                {
                    withheld.Add(field);
                }

                return same;
            }

            if (blank)
            {
                holders.Remove(field);
            }
            else if (bySync || !same)
            {
                holders[field] = writer;
            }

            return true;
        }

        // A sync that says nothing about the status gives a returning item its earlier one, whoever holds it.
        var currentStatus = (bySync ? item.StatusBeforeMissing : null) ?? item.Status;
        var status = wanted.Status is { } given && Settle(Status, given == currentStatus, blank: false) ? given : currentStatus;

        var name = Settle(Name, wanted.Name == item.Name, blank: false) ? wanted.Name : item.Name;
        var description = Settle(Description, wanted.Description == item.Description, wanted.Description is null) ? wanted.Description : item.Description;
        var group = Settle(OwnerGroup, wanted.OwnerGroupId == item.OwnerGroupId, wanted.OwnerGroupId is null) ? wanted.OwnerGroupId : item.OwnerGroupId;
        var ext = wanted.Ext?.DeepClone().AsObject() ?? [];
        foreach (var key in item.Ext.Select(p => p.Key).Union(ext.Select(p => p.Key), StringComparer.Ordinal).ToList())
        {
            var (before, after) = (item.Ext[key], ext[key]);
            if (Settle(Ext(key), JsonNode.DeepEquals(before, after), IsBlank(after)))
            {
                continue;
            }

            // Only a value someone holds is ever put back, so there is one.
            ext[key] = before?.DeepClone();
        }

        return new Resolution(new UpdateConfigurationItemRequest(name, description, status, group, ext), holders, withheld);
    }

    /// <summary>The owners of a new item's fields: its creator, for each one it gave a value.</summary>
    public static JsonObject ForNew(ConfigurationItem item, bool statusGiven, string writer)
    {
        var holders = new JsonObject { [Name] = writer };
        void Hold(string field, bool given)
        {
            if (given)
            {
                holders[field] = writer;
            }
        }

        Hold(Description, item.Description is not null);
        Hold(Status, statusGiven);
        Hold(OwnerGroup, item.OwnerGroupId is not null);
        foreach (var (key, value) in item.Ext)
        {
            Hold(Ext(key), !IsBlank(value));
        }

        return holders;
    }

    public bool MayWrite(string field, string writer) =>
        MayClear(field, writer)
        || LinkOf(HolderOf(field)!)?.MissingSince is not null
        || Rank(writer) < Standing(HolderOf(field)!);

    /// <summary>The status for an item none of its integrations has: what the strongest one that may set it asked for; null for no change.</summary>
    public CiStatus? MissingStatus() => item.Sources
        .Where(s => s.MissingStatus is not null)
        .Select(s => (Link: s, Writer: SourcePrecedence.Client(s.Source)))
        .Where(s => MayWrite(Status, s.Writer))
        .OrderBy(s => Rank(s.Writer))
        .Select(s => s.Link.MissingStatus)
        .FirstOrDefault();

    /// <summary>Only a field's owner may blank it: a source that doesn't know a value must not erase one another does.</summary>
    private bool MayClear(string field, string writer) =>
        HolderOf(field) is not { } holder || holder == writer || Standing(holder) is null;

    private string? HolderOf(string field) => (string?)item.FieldSources[field];

    private int Rank(string writer) => Standing(writer) ?? (Listed(writer) is >= 0 and var index ? index : int.MaxValue);

    /// <summary>Where a source stands, lower being stronger; null when its values aren't protected (it no longer syncs the item, or is people unlisted).</summary>
    private int? Standing(string holder)
    {
        var listed = Listed(holder);
        if (holder == SourcePrecedence.People)
        {
            return listed >= 0 ? listed : null;
        }

        if (LinkOf(holder) is not { } link)
        {
            return null;
        }

        // Links the order doesn't name come after it, first linked first.
        return listed >= 0
            ? listed
            : order.Count + item.Sources.Count(s => s.LinkedAt < link.LinkedAt || (s.LinkedAt == link.LinkedAt && string.CompareOrdinal(s.Source, link.Source) < 0));
    }

    private int Listed(string source)
    {
        for (var i = 0; i < order.Count; i++)
        {
            if (order[i] == source)
            {
                return i;
            }
        }

        return -1;
    }

    private ItemSource? LinkOf(string holder) =>
        holder.StartsWith(SourcePrecedence.ClientPrefix, StringComparison.Ordinal) ? item.SourceOf(holder[SourcePrecedence.ClientPrefix.Length..]) : null;

    /// <summary>Drops the owners of extension fields that ended up without a value, for example because a rule cleared them.</summary>
    public static JsonObject Prune(JsonObject fieldSources, JsonObject ext)
    {
        foreach (var field in fieldSources.Select(p => p.Key).Where(f => f.StartsWith(ExtPrefix, StringComparison.Ordinal) && IsBlank(ext[f[ExtPrefix.Length..]])).ToList())
        {
            fieldSources.Remove(field);
        }

        return fieldSources;
    }

    private static bool IsBlank(JsonNode? value) => value switch
    {
        null => true,
        JsonArray { Count: 0 } => true,
        JsonValue v when v.GetValueKind() == JsonValueKind.String => string.IsNullOrWhiteSpace(v.GetValue<string>()),
        _ => false,
    };
}
