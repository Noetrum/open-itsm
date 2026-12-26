namespace Noetrum.SharedKernel.Outbox;

/// <summary>
/// Why an event happened, when it wasn't a person or client acting directly. Automation copies the cause of
/// the event it reacts to (one level deeper) onto the changes it makes, which is how it detects loops.
/// </summary>
/// <param name="AutomationRule">Key of the automation rule whose action produced the event.</param>
/// <param name="Depth">How many automation steps led here: 1 for a rule reacting to a person's change.</param>
/// <param name="RootRule">The rule that started the chain, for scheduled rules: their own chain's changes don't count as
/// the item changing. Null on events recorded before it existed.</param>
public sealed record EventCause(string AutomationRule, int Depth, string? RootRule = null);
