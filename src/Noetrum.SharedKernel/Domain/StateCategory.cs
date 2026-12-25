namespace Noetrum.SharedKernel.Domain;

/// <summary>
/// Fixed lifecycle categories that every admin-defined status maps to. Core behaviour (SLA clocks,
/// reporting, automation triggers) depends on the category, never on a status name, so custom
/// lifecycles stay correct.
/// </summary>
public enum StateCategory
{
    New = 0,
    Active = 1,
    Pending = 2,
    Resolved = 3,
    Closed = 4,
}
