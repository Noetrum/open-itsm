using System.Xml.Linq;

namespace Noetrum.Modules.ServiceDesk.OData;

/// <summary>The feed's <c>$metadata</c>: its columns, their types, and which can't be filtered on or sorted by.</summary>
internal static class ODataMetadata
{
    public const string EntitySet = "WorkItems";

    private const string EntityType = "WorkItem";
    private const string Namespace = "Noetrum";
    private const string Capabilities = "Org.OData.Capabilities.V1";

    private static readonly XNamespace Edmx = "http://docs.oasis-open.org/odata/ns/edmx";
    private static readonly XNamespace Edm = "http://docs.oasis-open.org/odata/ns/edm";

    public static readonly string Xml = Build();

    private static string Build()
    {
        var type = new XElement(
            Edm + "EntityType",
            new XAttribute("Name", EntityType),
            new XElement(Edm + "Key", new XElement(Edm + "PropertyRef", new XAttribute("Name", "Id"))),
            ODataColumn.All.Select(c => new XElement(
                Edm + "Property",
                new XAttribute("Name", c.Name),
                new XAttribute("Type", c.Type),
                c.Required ? new XAttribute("Nullable", "false") : null,
                c.Type == ODataColumn.Time ? new XAttribute("Precision", "7") : null)));

        // Tells clients such as Power Query which filters and sorts to do themselves.
        var set = new XElement(
            Edm + "EntitySet",
            new XAttribute("Name", EntitySet),
            new XAttribute("EntityType", $"{Namespace}.{EntityType}"),
            Restriction("FilterRestrictions", "NonFilterableProperties", ODataColumn.All.Where(c => c.FilterField is null)),
            Restriction("SortRestrictions", "NonSortableProperties", ODataColumn.All.Where(c => c.SortField is null)));

        var document = new XElement(
            Edmx + "Edmx",
            new XAttribute(XNamespace.Xmlns + "edmx", Edmx),
            new XAttribute("Version", "4.0"),
            new XElement(
                Edmx + "Reference",
                new XAttribute("Uri", $"https://oasis-tcs.github.io/odata-vocabularies/vocabularies/{Capabilities}.xml"),
                new XElement(Edmx + "Include", new XAttribute("Namespace", Capabilities))),
            new XElement(
                Edmx + "DataServices",
                new XElement(
                    Edm + "Schema",
                    new XAttribute("Namespace", Namespace),
                    type,
                    new XElement(Edm + "EntityContainer", new XAttribute("Name", "Reports"), set))));
        return $"<?xml version=\"1.0\" encoding=\"utf-8\"?>\n{document.ToString(SaveOptions.DisableFormatting)}";
    }

    private static XElement Restriction(string term, string property, IEnumerable<ODataColumn> columns) => new(
        Edm + "Annotation",
        new XAttribute("Term", $"{Capabilities}.{term}"),
        new XElement(
            Edm + "Record",
            new XElement(
                Edm + "PropertyValue",
                new XAttribute("Property", property),
                new XElement(Edm + "Collection", columns.Select(c => new XElement(Edm + "PropertyPath", c.Name))))));
}
