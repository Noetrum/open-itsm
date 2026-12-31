using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Noetrum.Api.Conventions.Idempotency;
using Noetrum.Modules.Access.Data;
using Noetrum.Modules.Audit;
using Noetrum.Modules.Automation.Data;
using Noetrum.Modules.Cmdb.Data;
using Noetrum.Modules.EmailIntake.Data;
using Noetrum.Modules.Integrations.Data;
using Noetrum.Modules.Knowledge.Data;
using Noetrum.Modules.Metadata.Data;
using Noetrum.Modules.Notifications.Data;
using Noetrum.Modules.People.Data;
using Noetrum.Modules.ServiceDesk.Data;
using Noetrum.Modules.Settings.Data;
using Noetrum.Modules.Sla.Data;
using Noetrum.Persistence;
using Noetrum.Persistence.Outbox;

namespace Noetrum.Migrations.SqlServer;

/// <summary>
/// Lets <c>dotnet ef</c> create each module's context for SQL Server. The modules' own factories are for PostgreSQL,
/// whose migrations live with the module.
/// </summary>
internal abstract class SqlServerFactory<TContext>(string schema, Func<DbContextOptions<TContext>, TContext> create) : IDesignTimeDbContextFactory<TContext>
    where TContext : DbContext
{
    public TContext CreateDbContext(string[] args) => create(DesignTimeOptions.Create<TContext>(schema, DatabaseProvider.SqlServer));
}

internal sealed class AccessFactory() : SqlServerFactory<AccessDbContext>(AccessDbContext.SchemaName, options => new(options));

internal sealed class AuditFactory() : SqlServerFactory<AuditDbContext>(AuditDbContext.SchemaName, options => new(options));

internal sealed class AutomationFactory() : SqlServerFactory<AutomationDbContext>(AutomationDbContext.SchemaName, options => new(options));

internal sealed class CmdbFactory() : SqlServerFactory<CmdbDbContext>(CmdbDbContext.SchemaName, options => new(options));

internal sealed class EmailIntakeFactory() : SqlServerFactory<EmailIntakeDbContext>(EmailIntakeDbContext.SchemaName, options => new(options));

internal sealed class IdempotencyFactory() : SqlServerFactory<IdempotencyDbContext>(IdempotencyDbContext.SchemaName, options => new(options));

internal sealed class IntegrationsFactory() : SqlServerFactory<IntegrationsDbContext>(IntegrationsDbContext.SchemaName, options => new(options));

internal sealed class KnowledgeFactory() : SqlServerFactory<KnowledgeDbContext>(KnowledgeDbContext.SchemaName, options => new(options));

internal sealed class MetadataFactory() : SqlServerFactory<MetadataDbContext>(MetadataDbContext.SchemaName, options => new(options));

internal sealed class NotificationsFactory() : SqlServerFactory<NotificationsDbContext>(NotificationsDbContext.SchemaName, options => new(options));

internal sealed class OutboxFactory() : SqlServerFactory<OutboxDbContext>(OutboxDbContext.SchemaName, options => new(options));

internal sealed class PeopleFactory() : SqlServerFactory<PeopleDbContext>(PeopleDbContext.SchemaName, options => new(options));

internal sealed class ServiceDeskFactory() : SqlServerFactory<ServiceDeskDbContext>(ServiceDeskDbContext.SchemaName, options => new(options));

internal sealed class SettingsFactory() : SqlServerFactory<SettingsDbContext>(SettingsDbContext.SchemaName, options => new(options));

internal sealed class SlaFactory() : SqlServerFactory<SlaDbContext>(SlaDbContext.SchemaName, options => new(options));
