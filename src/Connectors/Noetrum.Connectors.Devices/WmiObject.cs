namespace Noetrum.Connectors.Devices;

/// <summary>An instance of a WMI class: its properties, each with one value or, for arrays, several.</summary>
internal sealed class WmiObject(ILookup<string, string> properties)
{
    public string? this[string property] => properties[property].FirstOrDefault();

    public IEnumerable<string> All(string property) => properties[property];
}
