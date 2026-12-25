using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Noetrum.Persistence.Auditing;
using Noetrum.SharedKernel.Auditing;

namespace Noetrum.Persistence.Tests;

public sealed class AuditingInterceptorTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);

    private enum Level
    {
        Low,
        High,
    }

    [Audited("test.widget")]
    private sealed class Widget
    {
        public Guid Id { get; set; }

        public string Name { get; set; } = string.Empty;

        public Level Level { get; set; }

        public JsonObject Ext { get; set; } = [];

        [AuditRedact]
        public string? Secret { get; set; }

        [AuditIgnore]
        public int Views { get; set; }
    }

    private sealed class Gadget
    {
        public Guid Id { get; set; }

        public string Name { get; set; } = string.Empty;
    }

    private sealed class TestContext(DbContextOptions<TestContext> options) : ModuleDbContext(options)
    {
        public DbSet<Widget> Widgets => Set<Widget>();

        public DbSet<Gadget> Gadgets => Set<Gadget>();

        protected override string Schema => "test";

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.Entity<Widget>().Property(w => w.Ext).HasJsonbConversion();
        }
    }

    private sealed class FixedActor(AuditActor actor) : IAuditActorAccessor
    {
        public AuditActor Current => actor;
    }

    private static TestContext CreateContext(string database, AuditActor? actor = null)
    {
        var interceptor = new AuditingInterceptor(new FixedActor(actor ?? new AuditActor("alice", AuditActorKind.User)), new FakeTimeProvider(Now));
        var options = new DbContextOptionsBuilder<TestContext>()
            .UseInMemoryDatabase(database)
            .AddInterceptors(interceptor)
            .Options;
        return new TestContext(options);
    }

    private static CancellationToken Ct => Xunit.TestContext.Current.CancellationToken;

    private static async Task<List<AuditEntry>> EntriesAsync(string database)
    {
        await using var context = CreateContext(database);
        return await context.AuditEntries.OrderBy(e => e.Id).ToListAsync(Ct);
    }

    [Fact]
    public async Task Changes_attributed_to_a_rule_carry_its_key_once()
    {
        var db = Guid.NewGuid().ToString();
        var widget = new Widget { Id = Guid.NewGuid(), Name = "VPN", Ext = new JsonObject { ["severity"] = "sev2" } };
        await using (var context = CreateContext(db))
        {
            context.Widgets.Add(widget);
            await context.SaveChangesAsync(Ct);

            widget.Name = "VPN down";
            widget.Level = Level.High;
            widget.Ext = new JsonObject { ["severity"] = "sev1", ["impact"] = "high" };
            context.AttributeToRule(widget, "level", "escalate");
            context.AttributeToRule(widget, "ext.severity", "derive_severity");
            await context.SaveChangesAsync(Ct);

            // Attributions are consumed by the save they belong to.
            widget.Level = Level.Low;
            await context.SaveChangesAsync(Ct);
        }

        // Same fake timestamp for every entry, so pick them by content rather than id order.
        var updates = (await EntriesAsync(db)).Where(e => e.Action == AuditAction.Updated).ToList();
        var update = updates.Single(e => e.Changes.Count > 1).Changes.ToDictionary(c => c.Path);
        Assert.Null(update["name"].RuleKey);
        Assert.Equal("escalate", update["level"].RuleKey);
        Assert.Equal("derive_severity", update["ext.severity"].RuleKey);
        Assert.Null(update["ext.impact"].RuleKey);
        Assert.Null(Assert.Single(updates.Single(e => e.Changes.Count == 1).Changes).RuleKey);
    }

    [Fact]
    public async Task Create_records_all_values_with_actor_time_and_json_keys()
    {
        var db = Guid.NewGuid().ToString();
        var id = Guid.NewGuid();
        await using (var context = CreateContext(db))
        {
            context.Widgets.Add(new Widget { Id = id, Name = "VPN", Level = Level.High, Ext = new JsonObject { ["severity"] = "sev1" } });
            await context.SaveChangesAsync(Ct);
        }

        var entry = Assert.Single(await EntriesAsync(db));
        Assert.Equal(AuditAction.Created, entry.Action);
        Assert.Equal("test.widget", entry.EntityType);
        Assert.Equal(id.ToString(), entry.EntityId);
        Assert.Equal("alice", entry.ActorId);
        Assert.Equal(AuditActorKind.User, entry.ActorKind);
        Assert.Equal(Now, entry.OccurredAt);
        Assert.Equal(["ext.severity", "level", "name"], entry.Changes.Select(c => c.Path).Order(StringComparer.Ordinal));
        Assert.Equal("High", entry.Changes.Single(c => c.Path == "level").New!.GetValue<string>());
        Assert.All(entry.Changes, c => Assert.Null(c.Old));
    }

    [Fact]
    public async Task Update_records_only_changed_fields_including_json_keys()
    {
        var db = Guid.NewGuid().ToString();
        var id = Guid.NewGuid();
        await using (var context = CreateContext(db))
        {
            context.Widgets.Add(new Widget { Id = id, Name = "VPN", Ext = new JsonObject { ["severity"] = "sev2", ["site"] = "HQ" } });
            await context.SaveChangesAsync(Ct);
        }

        await using (var context = CreateContext(db))
        {
            var widget = await context.Widgets.SingleAsync(Ct);
            widget.Ext["severity"] = "sev1"; // in-place edit must be detected
            widget.Ext["owner"] = "net-ops";
            await context.SaveChangesAsync(Ct);
        }

        var update = (await EntriesAsync(db)).Single(e => e.Action == AuditAction.Updated);
        Assert.Collection(
            update.Changes.OrderBy(c => c.Path, StringComparer.Ordinal),
            c =>
            {
                Assert.Equal("ext.owner", c.Path);
                Assert.Null(c.Old);
                Assert.Equal("net-ops", c.New!.GetValue<string>());
            },
            c =>
            {
                Assert.Equal("ext.severity", c.Path);
                Assert.Equal("sev2", c.Old!.GetValue<string>());
                Assert.Equal("sev1", c.New!.GetValue<string>());
            });
    }

    [Fact]
    public async Task Update_without_effective_change_writes_no_entry()
    {
        var db = Guid.NewGuid().ToString();
        await using (var context = CreateContext(db))
        {
            context.Widgets.Add(new Widget { Id = Guid.NewGuid(), Name = "VPN" });
            await context.SaveChangesAsync(Ct);
        }

        await using (var context = CreateContext(db))
        {
            var widget = await context.Widgets.SingleAsync(Ct);
            widget.Name = "VPN";
            widget.Views++; // ignored property
            await context.SaveChangesAsync(Ct);
        }

        Assert.Single(await EntriesAsync(db));
    }

    [Fact]
    public async Task Redacted_values_are_never_stored()
    {
        var db = Guid.NewGuid().ToString();
        await using (var context = CreateContext(db))
        {
            context.Widgets.Add(new Widget { Id = Guid.NewGuid(), Name = "API", Secret = "s3cr3t" });
            await context.SaveChangesAsync(Ct);
        }

        await using (var context = CreateContext(db))
        {
            (await context.Widgets.SingleAsync(Ct)).Secret = "rotated";
            await context.SaveChangesAsync(Ct);
        }

        var entries = await EntriesAsync(db);
        var secretChanges = entries.SelectMany(e => e.Changes).Where(c => c.Path == "secret").ToList();
        Assert.Equal(2, secretChanges.Count);
        Assert.DoesNotContain(entries.SelectMany(e => e.Changes), c => c.Old?.ToJsonString().Contains("s3cr3t", StringComparison.Ordinal) == true
            || c.New?.ToJsonString().Contains("s3cr3t", StringComparison.Ordinal) == true
            || c.New?.ToJsonString().Contains("rotated", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task Delete_records_old_values()
    {
        var db = Guid.NewGuid().ToString();
        await using (var context = CreateContext(db))
        {
            context.Widgets.Add(new Widget { Id = Guid.NewGuid(), Name = "Old" });
            await context.SaveChangesAsync(Ct);
        }

        await using (var context = CreateContext(db, AuditActor.System))
        {
            context.Widgets.Remove(await context.Widgets.SingleAsync(Ct));
            await context.SaveChangesAsync(Ct);
        }

        var delete = (await EntriesAsync(db)).Single(e => e.Action == AuditAction.Deleted);
        Assert.Equal("system", delete.ActorId);
        Assert.Equal("Old", delete.Changes.Single(c => c.Path == "name").Old!.GetValue<string>());
        Assert.All(delete.Changes, c => Assert.Null(c.New));
    }

    [Fact]
    public async Task Entities_without_audited_attribute_are_not_audited()
    {
        var db = Guid.NewGuid().ToString();
        await using (var context = CreateContext(db))
        {
            context.Gadgets.Add(new Gadget { Id = Guid.NewGuid(), Name = "x" });
            await context.SaveChangesAsync(Ct);
        }

        Assert.Empty(await EntriesAsync(db));
    }

    [Fact]
    public async Task Audit_entries_are_append_only()
    {
        var db = Guid.NewGuid().ToString();
        await using (var context = CreateContext(db))
        {
            context.Widgets.Add(new Widget { Id = Guid.NewGuid(), Name = "x" });
            await context.SaveChangesAsync(Ct);
        }

        await using (var context = CreateContext(db))
        {
            context.AuditEntries.Remove(await context.AuditEntries.SingleAsync(Ct));

            await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync(Ct));
        }
    }
}
