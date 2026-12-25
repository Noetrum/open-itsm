namespace Noetrum.Modules.Metadata.Domain;

/// <summary>The storage family a type belongs to; every type in a lineage shares its root's family.</summary>
public enum BaseFamily
{
    WorkItem = 0,
    ConfigurationItem = 1,
    Record = 2,
}

public enum FieldType
{
    Text = 0,
    LongText = 1,
    WholeNumber = 2,
    Number = 3,
    Boolean = 4,
    Date = 5,
    DateTime = 6,
    Choice = 7,
    MultiChoice = 8,
    Person = 9,
    Group = 10,
    Reference = 11,
}

public enum RuleKind
{
    /// <summary>The condition must be truthy for the record to be saved; otherwise <c>Message</c> is reported.</summary>
    Validation = 0,
}
