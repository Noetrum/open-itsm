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

/// <summary>
/// What a rule does. Field and form rules (<see cref="Default"/> to <see cref="AllowedOptions"/>) run live
/// in forms and again on save; <see cref="SetFields"/> runs only on save. See <c>RuleEngine</c> for the order.
/// </summary>
public enum RuleKind
{
    /// <summary>The condition must be truthy for the record to be saved; otherwise <c>Message</c> is reported.</summary>
    Validation = 0,

    /// <summary>On create, when the field is empty and the condition holds (or there is none), sets it to <c>Value</c>.</summary>
    Default = 1,

    /// <summary>When the condition holds (or there is none), the field is always <c>Value</c>; callers can't set it.</summary>
    Calculated = 2,

    /// <summary>When the condition holds (or there is none), callers can't change the field.</summary>
    ReadOnly = 3,

    /// <summary>Form hint only: the field is shown when the condition holds. Not a security control.</summary>
    Visible = 4,

    /// <summary>When the condition holds (or there is none), a choice field only accepts <c>AllowedOptions</c>.</summary>
    AllowedOptions = 5,

    /// <summary>Before save, when the condition holds (or there is none), sets each path in <c>Assignments</c>.</summary>
    SetFields = 6,
}
