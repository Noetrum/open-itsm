namespace Noetrum.Modules.People.Domain;

/// <summary>A list whose columns people choose.</summary>
public enum ListKind
{
    WorkItems,
    ConfigurationItems,
}

/// <summary>The columns a person chose for a list. Without a row they see the default ones.</summary>
public sealed class ListColumnChoice(Guid personId, ListKind list, string columns)
{
    public Guid PersonId { get; private init; } = personId;

    public ListKind List { get; private init; } = list;

    /// <summary>Field paths in order, separated by commas.</summary>
    public string Columns { get; private set; } = columns;

    public void Choose(string columns) => Columns = columns;
}
