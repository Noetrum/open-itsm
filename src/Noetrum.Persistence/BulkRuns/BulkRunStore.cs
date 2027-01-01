using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Persistence.BulkRuns;

/// <summary>Keeps a module's bulk runs in its own tables. Who may see and undo which run is up to the module.</summary>
public static class BulkRunStore
{
    /// <summary>How long a run can be undone. It holds earlier values, so it isn't kept longer than it's of use.</summary>
    public static readonly TimeSpan KeptFor = TimeSpan.FromDays(30);

    public const int MaxListed = 50;

    public static void AddBulkRuns(this ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<BulkRun>(run =>
        {
            run.ToTable("bulk_runs");
            run.HasKey(r => r.Id);
            run.Property(r => r.Id).ValueGeneratedNever();
            run.Property(r => r.Name).HasMaxLength(BulkRun.NameMaxLength);
            run.HasIndex(r => r.StartedAt);
        });

        modelBuilder.Entity<BulkRunChange>(change =>
        {
            change.ToTable("bulk_run_changes");
            change.HasKey(c => c.Id);
            change.Property(c => c.Id).ValueGeneratedNever();
            change.Property(c => c.Before).HasJsonbConversion();
            change.Property(c => c.After).HasJsonbConversion();
            change.HasOne<BulkRun>().WithMany().HasForeignKey(c => c.RunId).OnDelete(DeleteBehavior.Cascade);
            change.HasIndex(c => c.RunId);
        });
    }

    /// <summary>Saves a new run, before any of its changes, and deletes the ones too old to undo.</summary>
    public static async Task<BulkRun> StartAsync(DbContext db, string name, Guid? startedById, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var oldest = now - KeptFor;
        await db.Set<BulkRun>().Where(r => r.StartedAt < oldest).ExecuteDeleteAsync(cancellationToken);
        var run = new BulkRun(OrderedIds.Next(now), name, startedById, now);
        db.Add(run);
        await db.SaveChangesAsync(cancellationToken);
        return run;
    }

    /// <summary>Adds what the run changed on an item, to be saved with the edit.</summary>
    public static void Record(
        DbContext db, Guid runId, Guid itemId, JsonObject previous, JsonObject current, IReadOnlyCollection<string> fields, IReadOnlyCollection<string> together, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(db);
        if (FieldChanges.Between(previous, current, fields, together) is var (before, after))
        {
            db.Add(new BulkRunChange(OrderedIds.Next(now), runId, itemId, before, after));
        }
    }

    /// <summary>The run's id, or null when it changed nothing: then there's nothing to undo, and it's deleted.</summary>
    public static async Task<Guid?> FinishAsync(DbContext db, Guid runId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        if (await db.Set<BulkRunChange>().AnyAsync(c => c.RunId == runId, cancellationToken))
        {
            return runId;
        }

        await db.Set<BulkRun>().Where(r => r.Id == runId).ExecuteDeleteAsync(cancellationToken);
        return null;
    }

    /// <summary>The newest runs that can still be undone, with anything left to undo or not.</summary>
    /// <param name="anyones">Everyone's runs, rather than only those of <paramref name="personId"/>.</param>
    public static async Task<List<BulkRunRow>> ListAsync(DbContext db, Guid? personId, bool anyones, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var changes = db.Set<BulkRunChange>();
        return await Reachable(db, personId, anyones, now)
            .Where(r => changes.Any(c => c.RunId == r.Id))
            .OrderByDescending(r => r.Id)
            .Take(MaxListed)
            .Select(r => new BulkRunRow(
                r.Id, r.Name, r.StartedAt, r.StartedById, changes.Count(c => c.RunId == r.Id), changes.Count(c => c.RunId == r.Id && c.UndoneAt != null)))
            .ToListAsync(cancellationToken);
    }

    /// <summary>The ids of the run's changes that haven't been undone, or null when there's no such run for this person.</summary>
    public static async Task<List<Guid>?> FindLeftAsync(DbContext db, Guid runId, Guid? personId, bool anyones, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        return await Reachable(db, personId, anyones, now).AnyAsync(r => r.Id == runId, cancellationToken)
            ? await db.Set<BulkRunChange>().Where(c => c.RunId == runId && c.UndoneAt == null).OrderBy(c => c.Id).Select(c => c.Id).ToListAsync(cancellationToken)
            : null;
    }

    private static IQueryable<BulkRun> Reachable(DbContext db, Guid? personId, bool anyones, DateTimeOffset now)
    {
        var oldest = now - KeptFor;
        return db.Set<BulkRun>().AsNoTracking().Where(r => r.StartedAt >= oldest && (anyones || (personId != null && r.StartedById == personId)));
    }
}
