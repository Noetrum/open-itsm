using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Noetrum.Modules.Access.Domain;
using Noetrum.Persistence;

namespace Noetrum.Modules.Access.Data;

public sealed class AccessDbContext(DbContextOptions<AccessDbContext> options) : ModuleDbContext(options)
{
    public const string SchemaName = "access";

    public DbSet<CustomRole> Roles => Set<CustomRole>();

    public DbSet<RoleAssignment> Assignments => Set<RoleAssignment>();

    protected override string Schema => SchemaName;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<CustomRole>(role =>
        {
            role.ToTable("roles");
            role.HasKey(r => r.Id);
            role.Property(r => r.Id).ValueGeneratedNever();
            role.Property(r => r.Key).HasMaxLength(CustomRole.KeyMaxLength);
            role.Property(r => r.Name).HasMaxLength(CustomRole.NameMaxLength);
            role.Property(r => r.Description).HasMaxLength(CustomRole.DescriptionMaxLength);
            role.Property(r => r.Grants).HasJsonbConversion();
            role.Property(r => r.Version).IsRowVersion();
            role.HasIndex(r => r.Key).IsUnique();
        });

        modelBuilder.Entity<RoleAssignment>(assignment =>
        {
            assignment.ToTable("role_assignments", t =>
                t.HasCheckConstraint("ck_role_assignments_one_principal", "(person_id IS NULL) <> (group_id IS NULL)"));
            assignment.HasKey(a => a.Id);
            assignment.Property(a => a.Id).ValueGeneratedNever();
            assignment.Property(a => a.RoleKey).HasMaxLength(CustomRole.KeyMaxLength);
            assignment.Property(a => a.Reason).HasMaxLength(RoleAssignment.ReasonMaxLength);
            assignment.HasIndex(a => a.PersonId);
            assignment.HasIndex(a => a.GroupId);
            assignment.HasIndex(a => a.RoleKey);
        });
    }
}

/// <summary>Used by <c>dotnet ef</c> to create migrations without starting the host.</summary>
internal sealed class AccessDbContextDesignTimeFactory : IDesignTimeDbContextFactory<AccessDbContext>
{
    public AccessDbContext CreateDbContext(string[] args) =>
        new(DesignTimeOptions.Create<AccessDbContext>(AccessDbContext.SchemaName));
}
