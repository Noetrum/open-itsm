namespace Noetrum.Modules.ServiceDesk.Contracts;

/// <summary>A person something arrived from, such as the verified sender of an email.</summary>
/// <param name="Subject">Their identity-provider subject; audit entries name them by it.</param>
/// <param name="Via">Recorded on the audit entries as the channel, e.g. <c>email:desk</c>.</param>
/// <param name="ViaReference">Recorded on the audit entries, e.g. the email intake record's message key.</param>
public sealed record IntakeSender(Guid PersonId, string Subject, string? Via = null, string? ViaReference = null);

/// <param name="StateCategory"><c>New</c>, <c>Active</c>, <c>Pending</c>, <c>Resolved</c> or <c>Closed</c>; tolerate new values.</param>
public sealed record IntakeItem(Guid Id, string Number, Guid RequesterId, string StateCategory);

/// <summary>
/// Work items raised and followed up from outside the app (email). Unlike <see cref="IWorkItemAutomation"/>, this
/// acts as a person with narrow rights: they raise items for themselves only, with the type's defaults, and reply
/// publicly only on items they requested. Validation, business rules and lifecycles apply as usual.
/// </summary>
public interface IWorkItemIntake
{
    /// <summary>Finds an item by its number (such as <c>INC000123</c>), ignoring case.</summary>
    Task<IntakeItem?> FindByNumberAsync(string number, CancellationToken cancellationToken);

    /// <summary>
    /// Raises an item with the sender as requester. <paramref name="source"/> and <paramref name="externalId"/> name
    /// what it came from; asking again with the same pair returns the item already raised instead of a second one.
    /// </summary>
    Task<WorkItemCommandResult> CreateAsync(
        IntakeSender sender, string typeKey, string title, string? description, string source, string externalId, CancellationToken cancellationToken);

    /// <summary>
    /// Adds the sender's reply as a public note. Refused unless they're the item's requester, or when the item is
    /// closed. The same <paramref name="noteId"/> on a retry adds nothing more.
    /// </summary>
    Task<WorkItemCommandResult> AddReplyAsync(Guid itemId, IntakeSender sender, string body, Guid noteId, CancellationToken cancellationToken);
}
