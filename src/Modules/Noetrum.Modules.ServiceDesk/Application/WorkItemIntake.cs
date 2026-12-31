using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence.Auditing;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>Work items raised and followed up from outside the app (see <see cref="IWorkItemIntake"/>).</summary>
internal sealed partial class WorkItemIntake(
    ServiceDeskDbContext db,
    WorkItemService service,
    TimeProvider timeProvider,
    ILogger<WorkItemIntake> logger) : IWorkItemIntake
{
    public async Task<IntakeItem?> FindByNumberAsync(string number, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(number);
        var match = NumberPattern().Match(number);
        if (!match.Success || !long.TryParse(match.Groups[2].ValueSpan, out var value))
        {
            return null;
        }

        var item = await db.WorkItems.AsNoTracking().SingleOrDefaultAsync(w => w.Number == value, cancellationToken);

        // The prefix must match too, so INC000005 doesn't find REQ000005.
        return item is null || !string.Equals(WorkItem.NumberPrefix(item.CoreTypeKey), match.Groups[1].Value, StringComparison.OrdinalIgnoreCase)
            ? null
            : new IntakeItem(item.Id, WorkItem.FormatNumber(item.CoreTypeKey, item.Number), item.RequesterId, item.StateCategory.ToString());
    }

    public async Task<WorkItemCommandResult> CreateAsync(
        IntakeSender sender, string typeKey, string title, string? description, string source, string externalId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sender);

        using var actorScope = AuditActorScope.Begin(new AuditActor(sender.Subject, AuditActorKind.User, sender.Via, sender.ViaReference));
        try
        {
            db.ChangeTracker.Clear();
            var existing = await db.ExternalRefs.AsNoTracking()
                .Where(r => r.Source == source && r.ExternalId == externalId)
                .Select(r => (Guid?)r.WorkItemId)
                .SingleOrDefaultAsync(cancellationToken);
            if (existing is { } id)
            {
                LogRepeated(logger, source, id);
                return new WorkItemCommandResult(id, []);
            }

            // For themselves, with the type's defaults: no priority, routing or extension fields from outside.
            var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var result = await service.CreateCoreAsync(
                new WorkItemService.NewWorkItem(typeKey, title, description, null, sender.PersonId, sender.PersonId, null, null, null)
                {
                    ExternalRef = new WorkItemService.NewExternalRef(source, externalId),
                    DefaultChannel = "email",
                },
                errors,
                cause: null,
                cancellationToken);
            LogCreated(logger, typeKey, source, result.Value?.Item.Id, result.Error?.Kind);
            return result.Error is { } error
                ? new WorkItemCommandResult(null, Messages(error))
                : new WorkItemCommandResult(result.Value!.Item.Id, []);
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    public async Task<WorkItemCommandResult> AddReplyAsync(Guid itemId, IntakeSender sender, string body, Guid noteId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sender);

        using var actorScope = AuditActorScope.Begin(new AuditActor(sender.Subject, AuditActorKind.User, sender.Via, sender.ViaReference));
        try
        {
            db.ChangeTracker.Clear();
            var item = await db.WorkItems.AsNoTracking().SingleOrDefaultAsync(w => w.Id == itemId, cancellationToken);
            if (item is null)
            {
                return new WorkItemCommandResult(null, ["Work item not found."]);
            }

            if (item.RequesterId != sender.PersonId)
            {
                return new WorkItemCommandResult(itemId, ["Only the requester can reply by email."]);
            }

            if (await db.Notes.AsNoTracking().AnyAsync(n => n.Id == noteId && n.WorkItemId == itemId, cancellationToken))
            {
                return new WorkItemCommandResult(itemId, []);
            }

            if (item.StateCategory == StateCategory.Closed)
            {
                return new WorkItemCommandResult(itemId, ["The item is closed."]);
            }

            var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var text = WorkItemService.ValidateNoteBody(body, errors);
            if (text is null)
            {
                return new WorkItemCommandResult(itemId, [.. errors.SelectMany(e => e.Value)]);
            }

            var note = Note.ByPerson(noteId, itemId, text, NoteVisibility.Public, sender.PersonId, timeProvider.GetUtcNow());
            var result = await service.SaveNoteAsync(note, item.TypeKey, cause: null, cancellationToken);
            LogReplied(logger, itemId, noteId);
            return result.Error is { } error ? new WorkItemCommandResult(itemId, Messages(error)) : new WorkItemCommandResult(itemId, []);
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    public Task<int> GetMaxFileBytesAsync(CancellationToken cancellationToken) => service.GetMaxAttachmentBytesAsync(cancellationToken);

    public async Task<WorkItemCommandResult> AddFileAsync(Guid itemId, IntakeSender sender, string fileName, byte[] content, Guid fileId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sender);

        using var actorScope = AuditActorScope.Begin(new AuditActor(sender.Subject, AuditActorKind.User, sender.Via, sender.ViaReference));
        try
        {
            db.ChangeTracker.Clear();
            var item = await db.WorkItems.AsNoTracking().SingleOrDefaultAsync(w => w.Id == itemId, cancellationToken);
            if (item is null)
            {
                return new WorkItemCommandResult(null, ["Work item not found."]);
            }

            if (item.RequesterId != sender.PersonId)
            {
                return new WorkItemCommandResult(itemId, ["Only the requester can send files by email."]);
            }

            return await service.AddReceivedFileAsync(item, fileName, content, fileId, sender.PersonId, cancellationToken) is { } error
                ? new WorkItemCommandResult(itemId, Messages(error))
                : new WorkItemCommandResult(itemId, []);
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    private static List<string> Messages(WorkItemError error) =>
        error.Errors.Count == 0 && error.Detail is { } detail ? [detail]
            : [.. error.Errors.SelectMany(e => e.Value.Select(m => e.Key.Length == 0 ? m : $"{e.Key}: {m}"))];

    [GeneratedRegex(@"^([A-Za-z]{2,10})(\d{1,18})$", RegexOptions.CultureInvariant)]
    private static partial Regex NumberPattern();

    [LoggerMessage(EventId = 4050, Level = LogLevel.Information, Message = "Intake from {Source} raised a {TypeKey} work item {WorkItemId} (error: {ErrorKind})")]
    private static partial void LogCreated(ILogger logger, string typeKey, string source, Guid? workItemId, WorkItemErrorKind? errorKind);

    [LoggerMessage(EventId = 4051, Level = LogLevel.Information, Message = "Intake from {Source} was already raised as work item {WorkItemId}")]
    private static partial void LogRepeated(ILogger logger, string source, Guid workItemId);

    [LoggerMessage(EventId = 4052, Level = LogLevel.Information, Message = "Requester replied to work item {WorkItemId} from outside the app (note {NoteId})")]
    private static partial void LogReplied(ILogger logger, Guid workItemId, Guid noteId);
}
