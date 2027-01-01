using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Noetrum.Authorization;
using Noetrum.Modules.Metadata.Contracts;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.ServiceDesk.Contracts;
using Noetrum.Modules.ServiceDesk.Domain;
using Noetrum.Persistence.Auditing;
using Noetrum.SharedKernel.Domain;
using Noetrum.SharedKernel.Outbox;

namespace Noetrum.Modules.ServiceDesk.Application;

/// <summary>
/// Notes and the timeline. Who sees what:
/// <list type="bullet">
/// <item>Anyone who can read an item sees its public notes, its creation and its status changes.</item>
/// <item><c>workitems.read_internal</c> on the item adds internal notes and every other field change.</item>
/// <item>Adding a note needs <c>workitems.comment</c> on the item; an internal note also needs <c>workitems.read_internal</c>.</item>
/// </list>
/// </summary>
public sealed partial class WorkItemService
{
    public const int DefaultJournalPageSize = 50;
    public const int MaxJournalPageSize = 200;

    /// <summary>The audit entity type of work items (see <see cref="WorkItem"/>'s <c>[Audited]</c>).</summary>
    internal const string WorkItemAuditType = "servicedesk.work_item";

    private const string AutomationActorPrefix = "automation:";

    // Audit rows are read in batches and filtered in memory for callers who see only some changes.
    private const int AuditBatchSize = 200;

    /// <summary>Fields whose changes everyone who can read the item sees.</summary>
    private static readonly HashSet<string> PublicFields = new(StringComparer.Ordinal) { "status" };

    /// <summary>Internal bookkeeping that the timeline leaves out (shown through other fields).</summary>
    private static readonly HashSet<string> HiddenFields = new(StringComparer.Ordinal) { "stateCategory", "coreTypeKey" };

    public async Task<WorkItemResult<NoteDto>> AddNoteAsync(Guid id, AddNoteRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var actor = await GetActorAsync(cancellationToken);
        var item = await db.WorkItems.AsNoTracking()
            .Where(WorkItemAccess.Filter(actor, CorePermissions.WorkItemsRead))
            .SingleOrDefaultAsync(w => w.Id == id, cancellationToken);
        if (item is null)
        {
            return WorkItemError.NotFound;
        }

        if (actor.PersonId is not { } me || !WorkItemAccess.Allows(actor, CorePermissions.WorkItemsComment, item))
        {
            LogDenied(logger, "comment", id);
            return WorkItemError.Forbidden("You may view this work item but not add notes to it.");
        }

        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var body = ValidateNoteBody(request.Body, errors);
        if (request.Visibility is not { } visibility || !Enum.IsDefined(visibility))
        {
            AddError(errors, "visibility", "Choose Public (the requester sees it) or Internal.");
        }

        if (errors.Count > 0)
        {
            return Invalid(errors);
        }

        if (request.Visibility == NoteVisibility.Internal && !WorkItemAccess.Allows(actor, CorePermissions.WorkItemsReadInternal, item))
        {
            LogDenied(logger, "internal_note", id);
            return WorkItemError.Forbidden("Internal notes need workitems.read_internal on this work item.");
        }

        var now = timeProvider.GetUtcNow();
        var note = Note.ByPerson(OrderedIds.Next(now), id, body!, request.Visibility!.Value, me, now);
        return await SaveNoteAsync(note, item.TypeKey, cause: null, cancellationToken);
    }

    /// <summary>Adds a note as automation. The rule's configuration was checked when it was saved.</summary>
    internal async Task<WorkItemResult<NoteDto>> AddNoteCoreAsync(
        WorkItem item, string? body, NoteVisibility visibility, string ruleKey, EventCause cause, CancellationToken cancellationToken, Guid? noteId = null)
    {
        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var text = ValidateNoteBody(body, errors);
        if (errors.Count > 0 || !Enum.IsDefined(visibility))
        {
            return errors.Count > 0 ? Invalid(errors) : WorkItemError.Invalid("visibility", "Unknown note visibility.");
        }

        var now = timeProvider.GetUtcNow();
        var note = Note.ByAutomation(noteId ?? OrderedIds.Next(now), item.Id, text!, visibility, ruleKey, now);
        return await SaveNoteAsync(note, item.TypeKey, cause, cancellationToken);
    }

    internal async Task<WorkItemResult<NoteDto>> SaveNoteAsync(Note note, string typeKey, EventCause? cause, CancellationToken cancellationToken)
    {
        db.Notes.Add(note);
        db.EnqueueEvent(WorkItemEvents.NoteAdded,
            new WorkItemEvents.NoteAddedPayload(note.WorkItemId, note.Id, typeKey, note.Visibility.ToString(), note.AuthorId, cause, note.ChatId), note.CreatedAt);
        await db.SaveChangesAsync(cancellationToken);
        LogNoteAdded(logger, note.WorkItemId, note.Id, note.Visibility);

        var actors = await ResolveActorsAsync([], note.AuthorId is { } author ? [author] : [], cancellationToken);
        return ToNoteDto(note, actors);
    }

    public async Task<WorkItemResult<NotePage>> ListNotesAsync(Guid id, Guid? before, int? limit, CancellationToken cancellationToken)
    {
        var take = limit ?? DefaultJournalPageSize;
        if (take is < 1 or > MaxJournalPageSize)
        {
            return WorkItemError.Invalid("limit", $"Limit must be between 1 and {MaxJournalPageSize}.");
        }

        var (item, internalAccess) = await ReadForJournalAsync(id, cancellationToken);
        if (item is null)
        {
            return WorkItemError.NotFound;
        }

        var notes = await NotesQuery(id, internalAccess, before).Take(take + 1).ToListAsync(cancellationToken);
        var hasMore = notes.Count > take;
        notes = [.. notes.Take(take)];

        var actors = await ResolveActorsAsync([], [.. notes.Where(n => n.AuthorId is not null).Select(n => n.AuthorId!.Value)], cancellationToken);
        return new NotePage([.. notes.Select(n => ToNoteDto(n, actors))], hasMore ? notes[^1].Id : null);
    }

    /// <summary>
    /// Creation, field changes and notes, newest first. Audit entries and notes both have UUIDv7 ids, so one id
    /// cursor pages through the merged stream.
    /// </summary>
    public async Task<WorkItemResult<TimelinePage>> GetTimelineAsync(Guid id, Guid? before, int? limit, TimelineFilter show, CancellationToken cancellationToken)
    {
        var take = limit ?? DefaultJournalPageSize;
        if (take is < 1 or > MaxJournalPageSize)
        {
            return WorkItemError.Invalid("limit", $"Limit must be between 1 and {MaxJournalPageSize}.");
        }

        var (item, internalAccess) = await ReadForJournalAsync(id, cancellationToken);
        if (item is null)
        {
            return WorkItemError.NotFound;
        }

        var notes = show == TimelineFilter.Changes ? [] : await NotesQuery(id, internalAccess, before).Take(take + 1).ToListAsync(cancellationToken);
        var changes = show == TimelineFilter.Notes ? [] : await ReadAuditAsync(id, internalAccess, before, take + 1, cancellationToken);

        // Merge the two newest-first streams and keep one page; one more than a page tells us there are more.
        var merged = notes.Select(n => (n.Id, Note: (Note?)n, Audit: (AuditEntry?)null))
            .Concat(changes.Select(c => (c.Entry.Id, Note: (Note?)null, Audit: (AuditEntry?)c.Entry)))
            .OrderByDescending(e => e.Id)
            .Take(take + 1)
            .ToList();
        var hasMore = merged.Count > take;
        merged = [.. merged.Take(take)];

        var visibleChanges = changes.ToDictionary(c => c.Entry.Id, c => c.Changes);
        var subjects = merged.Where(e => e.Audit is { ActorKind: AuditActorKind.User or AuditActorKind.Service }).Select(e => e.Audit!.ActorId).ToList();
        var authors = merged.Where(e => e.Note?.AuthorId is not null).Select(e => e.Note!.AuthorId!.Value).ToList();
        var lookups = await LookupChangeValuesAsync(item.TypeKey, merged.Where(e => e.Audit is not null).SelectMany(e => visibleChanges[e.Id]), cancellationToken);
        var actors = await ResolveActorsAsync(subjects, authors, cancellationToken);

        var entries = merged.Select(e => e.Note is { } note
                ? new TimelineEntryDto(note.Id, TimelineEntryKind.Note, note.CreatedAt, NoteAuthor(note, actors), [], ToNoteDto(note, actors))
                : new TimelineEntryDto(
                    e.Audit!.Id,
                    e.Audit.Action == AuditAction.Created ? TimelineEntryKind.Created : TimelineEntryKind.Changed,
                    e.Audit.OccurredAt,
                    AuditActorDto(e.Audit, actors),
                    [.. visibleChanges[e.Id].Select(c => ToChangeDto(c, lookups))],
                    Note: null))
            .ToList();

        return new TimelinePage(entries, hasMore ? entries[^1].Id : null);
    }

    private async Task<(WorkItem? Item, bool InternalAccess)> ReadForJournalAsync(Guid id, CancellationToken cancellationToken)
    {
        var actor = await GetActorAsync(cancellationToken);
        var item = await db.WorkItems.AsNoTracking()
            .Where(WorkItemAccess.Filter(actor, CorePermissions.WorkItemsRead))
            .SingleOrDefaultAsync(w => w.Id == id, cancellationToken);
        return (item, item is not null && WorkItemAccess.Allows(actor, CorePermissions.WorkItemsReadInternal, item));
    }

    private IQueryable<Note> NotesQuery(Guid id, bool internalAccess, Guid? before)
    {
        var notes = db.Notes.AsNoTracking().Where(n => n.WorkItemId == id);
        if (!internalAccess)
        {
            notes = notes.Where(n => n.Visibility == NoteVisibility.Public);
        }

        if (before is { } cursor)
        {
            notes = notes.Where(n => n.Id.CompareTo(cursor) < 0);
        }

        return notes.OrderByDescending(n => n.Id);
    }

    /// <summary>
    /// Up to <paramref name="take"/> audit entries for the item, newest first, with the changes the caller may see.
    /// Entries left with nothing visible are skipped, except creation.
    /// </summary>
    private async Task<List<(AuditEntry Entry, IReadOnlyList<AuditChange> Changes)>> ReadAuditAsync(
        Guid id, bool internalAccess, Guid? before, int take, CancellationToken cancellationToken)
    {
        var entityId = id.ToString("D", CultureInfo.InvariantCulture);
        var result = new List<(AuditEntry, IReadOnlyList<AuditChange>)>();
        var cursor = before;
        while (result.Count < take)
        {
            var query = db.AuditEntries.AsNoTracking().Where(e => e.EntityType == WorkItemAuditType && e.EntityId == entityId);
            if (cursor is { } c)
            {
                query = query.Where(e => e.Id.CompareTo(c) < 0);
            }

            var batch = await query.OrderByDescending(e => e.Id).Take(AuditBatchSize).ToListAsync(cancellationToken);
            foreach (var entry in batch)
            {
                var visible = entry.Changes
                    .Where(ch => !HiddenFields.Contains(RootField(ch.Path)) && (internalAccess || PublicFields.Contains(RootField(ch.Path))))
                    .ToList();

                // Creation shows initial values to internal readers; others just see that the item was raised.
                if (entry.Action == AuditAction.Created)
                {
                    result.Add((entry, internalAccess ? visible : []));
                }
                else if (visible.Count > 0)
                {
                    result.Add((entry, visible));
                }

                if (result.Count == take)
                {
                    break;
                }
            }

            if (batch.Count < AuditBatchSize)
            {
                break;
            }

            cursor = batch[^1].Id;
        }

        return result;
    }

    private static string RootField(string path)
    {
        var dot = path.IndexOf('.', StringComparison.Ordinal);
        return dot < 0 ? path : path[..dot];
    }

    /// <summary>Display text for people, groups and statuses mentioned in the changes, looked up in batches.</summary>
    private async Task<ChangeLookups> LookupChangeValuesAsync(string typeKey, IEnumerable<AuditChange> changes, CancellationToken cancellationToken)
    {
        var personIds = new HashSet<Guid>();
        var groupIds = new HashSet<Guid>();
        var hasStatus = false;
        foreach (var change in changes)
        {
            switch (change.Path)
            {
                case "assigneeId" or "requesterId" or "createdById" or "requestedForId":
                    AddId(personIds, change.Old);
                    AddId(personIds, change.New);
                    break;
                case "assignmentGroupId":
                    AddId(groupIds, change.Old);
                    AddId(groupIds, change.New);
                    break;
                case "status":
                    hasStatus = true;
                    break;
            }
        }

        var people = await directory.GetPeopleAsync(personIds, cancellationToken);
        var groups = await directory.GetGroupsAsync(groupIds, cancellationToken);
        var lifecycle = hasStatus ? await schemas.GetLifecycleAsync(typeKey, cancellationToken) : null;
        return new ChangeLookups(people.ToDictionary(p => p.Key, p => p.Value.DisplayName), groups.ToDictionary(g => g.Key, g => g.Value.Name), lifecycle);

        static void AddId(HashSet<Guid> ids, JsonNode? value)
        {
            if (AsGuid(value) is { } id)
            {
                ids.Add(id);
            }
        }
    }

    private static Guid? AsGuid(JsonNode? value) =>
        value is JsonValue v && v.TryGetValue<string>(out var text) && Guid.TryParse(text, out var id) ? id : null;

    private static TimelineChangeDto ToChangeDto(AuditChange change, ChangeLookups lookups) =>
        new(change.Path, change.Old?.DeepClone(), change.New?.DeepClone(), lookups.Display(change.Path, change.Old), lookups.Display(change.Path, change.New), change.RuleKey);

    private sealed record ChangeLookups(IReadOnlyDictionary<Guid, string> People, IReadOnlyDictionary<Guid, string> Groups, LifecycleInfo? Lifecycle)
    {
        public string? Display(string path, JsonNode? value) => path switch
        {
            _ when value is null => null,
            "assigneeId" or "requesterId" or "createdById" or "requestedForId" => AsGuid(value) is { } p ? People.GetValueOrDefault(p, "Unknown person") : null,
            "assignmentGroupId" => AsGuid(value) is { } g ? Groups.GetValueOrDefault(g, "Unknown group") : null,
            "status" => value is JsonValue v && v.TryGetValue<string>(out var key) ? Lifecycle?.Find(key)?.Label ?? key : null,
            _ => null,
        };
    }

    private sealed record JournalActors(IReadOnlyDictionary<string, PersonInfo> BySubject, IReadOnlyDictionary<Guid, PersonInfo> ById);

    private async Task<JournalActors> ResolveActorsAsync(List<string> subjects, List<Guid> personIds, CancellationToken cancellationToken) =>
        new(subjects.Count == 0 ? new Dictionary<string, PersonInfo>() : await directory.GetPeopleBySubjectAsync(subjects, cancellationToken),
            personIds.Count == 0 ? new Dictionary<Guid, PersonInfo>() : await directory.GetPeopleAsync(personIds, cancellationToken));

    private static TimelineActorDto AuditActorDto(AuditEntry entry, JournalActors actors) => entry.ActorKind switch
    {
        AuditActorKind.User or AuditActorKind.Service => actors.BySubject.TryGetValue(entry.ActorId, out var person)
            ? new TimelineActorDto(entry.ActorKind == AuditActorKind.Service ? TimelineActorKind.Integration : TimelineActorKind.Person, person.Id, person.DisplayName, null)
            : new TimelineActorDto(entry.ActorKind == AuditActorKind.Service ? TimelineActorKind.Integration : TimelineActorKind.Person, null, "Unknown person", null),
        AuditActorKind.Automation => AutomationActor(entry.ActorId.StartsWith(AutomationActorPrefix, StringComparison.Ordinal) ? entry.ActorId[AutomationActorPrefix.Length..] : entry.ActorId),
        _ => new TimelineActorDto(TimelineActorKind.System, null, "System", null),
    };

    private static TimelineActorDto AutomationActor(string ruleKey) => new(TimelineActorKind.Automation, null, $"Automation: {ruleKey}", ruleKey);

    private static TimelineActorDto NoteAuthor(Note note, JournalActors actors) => note switch
    {
        { AuthorRule: { } rule } => AutomationActor(rule),
        { AuthorId: { } id } => PersonActor(id, actors),
        _ => new TimelineActorDto(TimelineActorKind.System, null, "System", null),
    };

    private static TimelineActorDto PersonActor(Guid id, JournalActors actors) => actors.ById.TryGetValue(id, out var person)
        ? new TimelineActorDto(person.Kind == PersonKind.Service ? TimelineActorKind.Integration : TimelineActorKind.Person, id, person.DisplayName, null)
        : new TimelineActorDto(TimelineActorKind.Person, id, "Unknown person", null);

    private static NoteDto ToNoteDto(Note note, JournalActors actors) =>
        new(note.Id, note.WorkItemId, note.Body, note.Visibility, NoteAuthor(note, actors), note.CreatedAt, note.ChatId);

    internal static string? ValidateNoteBody(string? body, Dictionary<string, List<string>> errors)
    {
        var text = body?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            AddError(errors, "body", "Write something in the note.");
            return null;
        }

        if (text.Length > Note.BodyMaxLength)
        {
            AddError(errors, "body", $"Notes can be at most {Note.BodyMaxLength} characters.");
            return null;
        }

        return text;
    }

    [LoggerMessage(EventId = 4040, Level = LogLevel.Information, Message = "Added {Visibility} note {NoteId} to work item {WorkItemId}")]
    private static partial void LogNoteAdded(ILogger logger, Guid workItemId, Guid noteId, NoteVisibility visibility);
}
