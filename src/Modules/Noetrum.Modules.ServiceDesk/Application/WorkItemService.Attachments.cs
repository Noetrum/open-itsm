using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>
/// Files on work items. Who may do what:
/// <list type="bullet">
/// <item>Anyone who can read an item sees its public files; <c>workitems.read_internal</c> on the item adds the internal ones.</item>
/// <item>Adding a file needs <c>workitems.attach</c> on the item; an internal one also needs <c>workitems.read_internal</c>.</item>
/// <item>People may remove files they added while they may still attach; others' files need <c>workitems.remove_attachments</c>.</item>
/// </list>
/// </summary>
public sealed partial class WorkItemService
{
    private const int BytesPerMegabyte = 1024 * 1024;

    public async Task<WorkItemResult<IReadOnlyList<AttachmentDto>>> ListAttachmentsAsync(Guid id, CancellationToken cancellationToken)
    {
        var actor = await GetActorAsync(cancellationToken);
        var (item, internalAccess) = await ReadForJournalAsync(id, cancellationToken);
        if (item is null)
        {
            return WorkItemError.NotFound;
        }

        var files = await AttachmentsQuery(id, internalAccess).OrderByDescending(a => a.Id).ToListAsync(cancellationToken);
        var actors = await ResolveActorsAsync([], [.. files.Select(a => a.UploadedById).Distinct()], cancellationToken);
        return new WorkItemResult<IReadOnlyList<AttachmentDto>>([.. files.Select(a => ToAttachmentDto(a, actors, MayRemove(actor, item, a)))], null);
    }

    public async Task<WorkItemResult<AttachmentDto>> AddAttachmentAsync(
        Guid id, string? fileName, NoteVisibility? visibility, Stream content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        var actor = await GetActorAsync(cancellationToken);
        var (item, internalAccess) = await ReadForJournalAsync(id, cancellationToken);
        if (item is null)
        {
            return WorkItemError.NotFound;
        }

        if (actor.PersonId is not { } me || !WorkItemAccess.Allows(actor, CorePermissions.WorkItemsAttach, item))
        {
            LogDenied(logger, "attach", id);
            return WorkItemError.Forbidden("You may view this work item but not add files to it.");
        }

        if (visibility is not { } who || !Enum.IsDefined(who))
        {
            return WorkItemError.Invalid("visibility", "Choose Public (the requester sees it) or Internal.");
        }

        if (who == NoteVisibility.Internal && !internalAccess)
        {
            LogDenied(logger, "internal_attachment", id);
            return WorkItemError.Forbidden("Internal files need workitems.read_internal on this work item.");
        }

        if (CheckFileName(fileName, out var name) is { } badName)
        {
            return badName;
        }

        if (await CheckAttachmentCountAsync(id, cancellationToken) is { } full)
        {
            return full;
        }

        // One byte more than the limit tells a file that fits from one that's too large, without reading all of it.
        var maxMegabytes = await settings.GetAsync(ServiceDeskSettings.MaxAttachmentMegabytes, cancellationToken);
        if (await ReadUpToAsync(content, maxMegabytes * BytesPerMegabyte, cancellationToken) is not { } data)
        {
            return WorkItemError.Invalid("file", $"Files can be at most {maxMegabytes} MB.");
        }

        if (data.Length == 0)
        {
            return WorkItemError.Invalid("file", "The file is empty.");
        }

        var now = timeProvider.GetUtcNow();
        var file = await SaveAttachmentAsync(OrderedIds.Next(now), item, name!, data, who, me, withMessage: false, now, cancellationToken);
        var actors = await ResolveActorsAsync([], [me], cancellationToken);
        return ToAttachmentDto(file, actors, canRemove: true);
    }

    public async Task<WorkItemResult<AttachmentFile>> ReadAttachmentAsync(Guid id, Guid attachmentId, CancellationToken cancellationToken)
    {
        var (item, internalAccess) = await ReadForJournalAsync(id, cancellationToken);
        if (item is null)
        {
            return WorkItemError.NotFound;
        }

        var name = await AttachmentsQuery(id, internalAccess).Where(a => a.Id == attachmentId).Select(a => a.FileName).SingleOrDefaultAsync(cancellationToken);
        if (name is null || await attachmentStore.ReadAsync(attachmentId, cancellationToken) is not { } data)
        {
            return WorkItemError.Missing("File not found.");
        }

        return new AttachmentFile(name, data);
    }

    public async Task<WorkItemError?> RemoveAttachmentAsync(Guid id, Guid attachmentId, CancellationToken cancellationToken)
    {
        var actor = await GetActorAsync(cancellationToken);
        var (item, internalAccess) = await ReadForJournalAsync(id, cancellationToken);
        if (item is null)
        {
            return WorkItemError.NotFound;
        }

        if (await AttachmentsQuery(id, internalAccess).AsTracking().SingleOrDefaultAsync(a => a.Id == attachmentId, cancellationToken) is not { } file)
        {
            return WorkItemError.Missing("File not found.");
        }

        if (!MayRemove(actor, item, file))
        {
            LogDenied(logger, "remove_attachment", id);
            return WorkItemError.Forbidden("You may only remove files you added.");
        }

        db.Attachments.Remove(file);
        await db.SaveChangesAsync(cancellationToken);
        LogAttachmentRemoved(logger, id, attachmentId);
        return null;
    }

    /// <summary>The largest file that can be added, in bytes; 0 when attachments are turned off.</summary>
    internal async Task<int> GetMaxAttachmentBytesAsync(CancellationToken cancellationToken) =>
        await settings.GetAsync(ServiceDeskSettings.MaxAttachmentsPerItem, cancellationToken) == 0
            ? 0
            : await settings.GetAsync(ServiceDeskSettings.MaxAttachmentMegabytes, cancellationToken) * BytesPerMegabyte;

    /// <summary>Adds a file from outside the app as public, unless the item already has it. The caller has checked who sent it.</summary>
    internal async Task<WorkItemError?> AddReceivedFileAsync(
        WorkItem item, string? fileName, byte[] data, Guid attachmentId, Guid personId, CancellationToken cancellationToken)
    {
        if (CheckFileName(fileName, out var name) is { } badName)
        {
            return badName;
        }

        if (data.Length == 0)
        {
            return WorkItemError.Invalid("file", "The file is empty.");
        }

        // Only public files count: saying nothing about an internal copy would hide the sender's file from them.
        var hash = Convert.ToHexStringLower(SHA256.HashData(data));
        if (await db.Attachments.AnyAsync(a => a.WorkItemId == item.Id && (a.Id == attachmentId || (a.Sha256 == hash && a.Visibility == NoteVisibility.Public)), cancellationToken))
        {
            return null;
        }

        if (await CheckAttachmentCountAsync(item.Id, cancellationToken) is { } full)
        {
            return full;
        }

        if (data.Length > await GetMaxAttachmentBytesAsync(cancellationToken))
        {
            return WorkItemError.Invalid("file", "The file is too large.");
        }

        await SaveAttachmentAsync(attachmentId, item, name!, data, NoteVisibility.Public, personId, withMessage: true, timeProvider.GetUtcNow(), cancellationToken);
        return null;
    }

    private async Task<Attachment> SaveAttachmentAsync(
        Guid attachmentId, WorkItem item, string name, byte[] data, NoteVisibility visibility, Guid uploadedBy, bool withMessage, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var file = new Attachment(attachmentId, item.Id, name, data.Length, Convert.ToHexStringLower(SHA256.HashData(data)), visibility, uploadedBy, now);
        db.Attachments.Add(file);
        await attachmentStore.AddAsync(file.Id, data, cancellationToken);
        db.EnqueueEvent(WorkItemEvents.AttachmentAdded,
            new WorkItemEvents.AttachmentAddedPayload(item.Id, file.Id, item.TypeKey, visibility.ToString(), uploadedBy, withMessage), now);
        await db.SaveChangesAsync(cancellationToken);
        LogAttachmentAdded(logger, visibility, file.Id, file.Size, item.Id);
        return file;
    }

    private WorkItemError? CheckFileName(string? fileName, out string? name)
    {
        name = Attachment.CleanFileName(fileName);
        return name is null ? WorkItemError.Invalid("fileName", $"Give the file a name of at most {Attachment.FileNameMaxLength} characters.")
            : attachmentOptions.CurrentValue.BlockedEnding(name) is { } ending ? WorkItemError.Invalid("fileName", $"Files ending in {ending} can't be attached.")
            : null;
    }

    private async Task<WorkItemError?> CheckAttachmentCountAsync(Guid id, CancellationToken cancellationToken)
    {
        var max = await settings.GetAsync(ServiceDeskSettings.MaxAttachmentsPerItem, cancellationToken);
        return max == 0 ? WorkItemError.Conflict("Attachments are turned off.")
            : await db.Attachments.CountAsync(a => a.WorkItemId == id, cancellationToken) >= max ? WorkItemError.Conflict($"A work item can have at most {max} files.")
            : null;
    }

    private IQueryable<Attachment> AttachmentsQuery(Guid id, bool internalAccess) =>
        db.Attachments.AsNoTracking().Where(a => a.WorkItemId == id && (internalAccess || a.Visibility == NoteVisibility.Public));

    private static bool MayRemove(Actor actor, WorkItem item, Attachment file) =>
        WorkItemAccess.Allows(actor, CorePermissions.WorkItemsRemoveAttachments, item)
        || (file.UploadedById == actor.PersonId && WorkItemAccess.Allows(actor, CorePermissions.WorkItemsAttach, item));

    /// <summary>The whole stream, or null when it has more than <paramref name="limit"/> bytes.</summary>
    private static async Task<byte[]?> ReadUpToAsync(Stream content, int limit, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await content.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > limit)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private static AttachmentDto ToAttachmentDto(Attachment file, JournalActors actors, bool canRemove) =>
        new(file.Id, file.WorkItemId, file.FileName, file.Size, file.Sha256, file.Visibility, PersonActor(file.UploadedById, actors), file.CreatedAt, canRemove);

    [LoggerMessage(EventId = 4200, Level = LogLevel.Information, Message = "Added {Visibility} attachment {AttachmentId} ({Size} bytes) to work item {WorkItemId}")]
    private static partial void LogAttachmentAdded(ILogger logger, NoteVisibility visibility, Guid attachmentId, long size, Guid workItemId);

    [LoggerMessage(EventId = 4201, Level = LogLevel.Information, Message = "Removed attachment {AttachmentId} from work item {WorkItemId}")]
    private static partial void LogAttachmentRemoved(ILogger logger, Guid workItemId, Guid attachmentId);
}
