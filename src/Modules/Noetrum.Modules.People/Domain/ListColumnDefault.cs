using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.People.Domain;

/// <summary>
/// The columns an administrator chose for everyone who hasn't chosen their own. Without a row, a list has the ones that come
/// with the web app.
/// </summary>
[Audited("people.list_columns")]
public sealed class ListColumnDefault(ListKind list, string columns)
{
    public ListKind List { get; private init; } = list;

    /// <summary>Field paths in order, separated by commas.</summary>
    public string Columns { get; private set; } = columns;

    public void Choose(string columns) => Columns = columns;
}
