namespace Noetrum.Modules.Metadata.Domain;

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
