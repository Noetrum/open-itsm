using System.Globalization;
using System.Text;
using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Modules.ServiceDesk.Domain;

/// <summary>A file on a work item. What it holds is kept apart (see <c>IAttachmentStore</c>), so listing files never loads them.</summary>
[Audited("servicedesk.attachment")]
public sealed class Attachment
{
    public const int FileNameMaxLength = 200;

    public Attachment(Guid id, Guid workItemId, string fileName, long size, string sha256, NoteVisibility visibility, Guid uploadedById, DateTimeOffset createdAt)
    {
        Id = id;
        WorkItemId = workItemId;
        FileName = fileName;
        Size = size;
        Sha256 = sha256;
        Visibility = visibility;
        UploadedById = uploadedById;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private init; }

    public Guid WorkItemId { get; private init; }

    public string FileName { get; private init; }

    /// <summary>In bytes.</summary>
    public long Size { get; private init; }

    /// <summary>Lowercase hex. Stays in the audit log when the file is removed, so it can still be recognised.</summary>
    public string Sha256 { get; private init; }

    /// <summary>Who may see it, by the same rules as notes.</summary>
    public NoteVisibility Visibility { get; private init; }

    public Guid UploadedById { get; private init; }

    public DateTimeOffset CreatedAt { get; private init; }

    /// <summary>
    /// The name without folders, or characters that would hide what the file is (control characters, and those that
    /// reverse text, so <c>annexe.pdf</c> can't really be an <c>.exe</c>). Null when nothing usable is left.
    /// </summary>
    public static string? CleanFileName(string? name)
    {
        if (name is null)
        {
            return null;
        }

        var last = name[(name.LastIndexOfAny(['/', '\\']) + 1)..];
        var text = new StringBuilder(last.Length);
        foreach (var rune in last.EnumerateRunes())
        {
            if (rune != Rune.ReplacementChar
                && Rune.GetUnicodeCategory(rune) is not (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator))
            {
                text.Append(rune.ToString());
            }
        }

        // Windows drops dots and spaces at the end, which would turn "setup.exe." into a program.
        var clean = text.ToString().TrimStart().TrimEnd('.', ' ');
        return clean.Length is > 0 and <= FileNameMaxLength ? clean : null;
    }
}

/// <summary>What an <see cref="Attachment"/> holds, when files are kept in the database.</summary>
public sealed class AttachmentContent(Guid id, byte[] data)
{
    /// <summary>The attachment's id.</summary>
    public Guid Id { get; private init; } = id;

    public byte[] Data { get; private init; } = data;
}
