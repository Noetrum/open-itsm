using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.People.Domain;
using Noetrum.Persistence;

namespace Noetrum.Modules.People.Data;

public sealed class PeopleDbContext(DbContextOptions<PeopleDbContext> options) : ModuleDbContext(options)
{
    public const string SchemaName = "people";

    public DbSet<Person> Persons => Set<Person>();

    public DbSet<Group> Groups => Set<Group>();

    public DbSet<GroupMembership> Memberships => Set<GroupMembership>();

    public DbSet<ListColumnChoice> ListColumnChoices => Set<ListColumnChoice>();

    public DbSet<ListColumnDefault> ListColumnDefaults => Set<ListColumnDefault>();

    protected override string Schema => SchemaName;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Person>(person =>
        {
            person.ToTable("persons");
            person.HasKey(p => p.Id);
            person.Property(p => p.Id).ValueGeneratedNever();
            person.Property(p => p.Issuer).HasMaxLength(Person.IssuerMaxLength);
            person.Property(p => p.Subject).HasMaxLength(Person.SubjectMaxLength);
            person.Property(p => p.Kind).HasConversion<string>().HasMaxLength(32);
            person.Property(p => p.DisplayName).HasMaxLength(Person.DisplayNameMaxLength);
            person.Property(p => p.Email).HasMaxLength(Person.EmailMaxLength);
            person.Property(p => p.DirectorySource).HasMaxLength(Person.DirectorySourceMaxLength);
            person.PrimitiveCollection(p => p.RoleGroups).HasDefaultValue(new List<string>());
            person.HasIndex(p => new { p.Issuer, p.Subject }).IsUnique();
            person.HasIndex(p => new { p.DirectorySource, p.Id });

            // Audit entries name actors by subject alone; the timeline resolves them to display names.
            person.HasIndex(p => p.Subject);
            person.HasIndex(p => p.DisplayName);
            person.HasIndex(p => p.ManagerId);
            person.HasOne<Person>().WithMany().HasForeignKey(p => p.ManagerId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<Group>(group =>
        {
            group.ToTable("groups");
            group.HasKey(g => g.Id);
            group.Property(g => g.Id).ValueGeneratedNever();
            group.Property(g => g.Key).HasMaxLength(Group.KeyMaxLength);
            group.Property(g => g.Name).HasMaxLength(Group.NameMaxLength);
            group.Property(g => g.Description).HasMaxLength(Group.DescriptionMaxLength);
            group.Property(g => g.ExternalId).HasMaxLength(Group.ExternalIdMaxLength);
            group.Property(g => g.DirectorySource).HasMaxLength(Person.DirectorySourceMaxLength);
            group.HasIndex(g => g.Key).IsUnique();
            group.HasIndex(g => g.ExternalId).IsUnique();
        });

        modelBuilder.Entity<ListColumnChoice>(choice =>
        {
            choice.ToTable("list_columns");
            choice.HasKey(c => new { c.PersonId, c.List });
            choice.Property(c => c.List).HasConversion<string>().HasMaxLength(32);
            choice.Property(c => c.Columns).HasMaxLength(ListColumns.StoredMaxLength);
            choice.HasOne<Person>().WithMany().HasForeignKey(c => c.PersonId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ListColumnDefault>(columns =>
        {
            columns.ToTable("list_column_defaults");
            columns.HasKey(c => c.List);
            columns.Property(c => c.List).HasConversion<string>().HasMaxLength(32);
            columns.Property(c => c.Columns).HasMaxLength(ListColumns.StoredMaxLength);
        });

        modelBuilder.Entity<GroupMembership>(membership =>
        {
            membership.ToTable("memberships");
            membership.HasKey(m => m.Id);
            membership.Property(m => m.Id).ValueGeneratedNever();
            membership.Property(m => m.Source).HasConversion<string>().HasMaxLength(32);
            membership.HasIndex(m => new { m.GroupId, m.PersonId }).IsUnique();
            membership.HasIndex(m => m.PersonId);
            membership.HasOne<Group>().WithMany().HasForeignKey(m => m.GroupId).OnDelete(DeleteBehavior.Cascade);
            membership.HasOne<Person>().WithMany().HasForeignKey(m => m.PersonId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}

/// <summary>Used by <c>dotnet ef</c> to create migrations without starting the host.</summary>
internal sealed class PeopleDbContextDesignTimeFactory : IDesignTimeDbContextFactory<PeopleDbContext>
{
    public PeopleDbContext CreateDbContext(string[] args) =>
        new(DesignTimeOptions.Create<PeopleDbContext>(PeopleDbContext.SchemaName));
}
