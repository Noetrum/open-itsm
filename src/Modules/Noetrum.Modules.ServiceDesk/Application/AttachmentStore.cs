using Microsoft.EntityFrameworkCore;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.ServiceDesk.Domain;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>Where the contents of attachments are kept. Callers have checked access, and save the database context after <see cref="AddAsync"/>.</summary>
public interface IAttachmentStore
{
    Task AddAsync(Guid attachmentId, byte[] content, CancellationToken cancellationToken);

    /// <summary>Null when there's no such content.</summary>
    Task<byte[]?> ReadAsync(Guid attachmentId, CancellationToken cancellationToken);
}

/// <summary>
/// Keeps contents in the database, so they're saved in the same transaction as the attachment and covered by the same
/// backup. A foreign key removes them along with the attachment or its work item.
/// </summary>
internal sealed class DatabaseAttachmentStore(ServiceDeskDbContext db) : IAttachmentStore
{
    public Task AddAsync(Guid attachmentId, byte[] content, CancellationToken cancellationToken)
    {
        db.AttachmentContents.Add(new AttachmentContent(attachmentId, content));
        return Task.CompletedTask;
    }

    public Task<byte[]?> ReadAsync(Guid attachmentId, CancellationToken cancellationToken) =>
        db.AttachmentContents.AsNoTracking().Where(c => c.Id == attachmentId).Select(c => c.Data).SingleOrDefaultAsync(cancellationToken);
}
