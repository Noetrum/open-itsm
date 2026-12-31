namespace Noetrum.Modules.Cmdb.Domain;

/// <summary>A program that was found on at least one device, once per name and publisher. Kept when the last device loses it; lists leave it out then.</summary>
public sealed class SoftwareTitle
{
    public const int NameMaxLength = 200;
    public const int PublisherMaxLength = 200;

    public SoftwareTitle(Guid id, string name, string publisher)
    {
        Id = id;
        Name = name;
        Publisher = publisher;
    }

    public Guid Id { get; private init; }

    public string Name { get; private init; }

    /// <summary>The name in lower case, to sort and page by; the database fills it in.</summary>
    public string SortName { get; private init; } = string.Empty;

    /// <summary>Empty when unknown, so that the unique index covers those too.</summary>
    public string Publisher { get; private init; }
}
