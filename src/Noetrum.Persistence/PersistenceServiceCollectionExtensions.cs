using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Noetrum.Persistence.Auditing;
using Noetrum.Persistence.Outbox;
using Noetrum.Persistence.SampleData;

namespace Noetrum.Persistence;

public static class PersistenceServiceCollectionExtensions
{
    public const string MigrationsHistoryTable = "__ef_migrations_history";

    /// <summary>Holds the SQL Server migrations of every context. PostgreSQL's are in each context's own assembly.</summary>
    public const string SqlServerMigrationsAssembly = "Noetrum.Migrations.SqlServer";

    private static readonly UnusableTextInterceptor UnusableText = new();

    /// <summary>Registers a module DbContext with snake_case naming, its own schema and migration history, and auditing.</summary>
    public static IServiceCollection AddModuleDbContext<TContext>(
        this IServiceCollection services,
        IConfiguration configuration,
        string schema,
        int migrationOrder = 100)
        where TContext : ModuleDbContext
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);
        services.AddNoetrumPersistence(configuration);

        services.AddDbContext<TContext>((sp, options) =>
        {
            var database = sp.GetRequiredService<IOptions<DatabaseOptions>>().Value;
            Configure(options, database.Provider, database.ConnectionString, schema)
                .AddInterceptors(sp.GetRequiredService<AuditingInterceptor>());
        });

        services.AddSingleton<IModuleDatabase>(new ModuleDatabase<TContext>(schema, migrationOrder));
        return services;
    }

    /// <summary>Options shared by runtime and design-time (migrations) configuration.</summary>
    public static DbContextOptionsBuilder Configure(DbContextOptionsBuilder options, DatabaseProvider provider, string connectionString, string schema)
    {
        ArgumentNullException.ThrowIfNull(options);
        _ = provider switch
        {
            DatabaseProvider.PostgreSql => options.UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable(MigrationsHistoryTable, schema)),
            DatabaseProvider.SqlServer => options.UseSqlServer(connectionString, sqlServer => sqlServer
                .MigrationsHistoryTable(MigrationsHistoryTable, schema)
                .MigrationsAssembly(SqlServerMigrationsAssembly)
                .UseCompatibilityLevel(160))
                .AddInterceptors(UnusableText),
            _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, "Unknown database provider."),
        };
        return options.UseSnakeCaseNamingConvention();
    }

    private static IServiceCollection AddNoetrumPersistence(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        if (services.Any(d => d.ServiceType == typeof(AuditingInterceptor)))
        {
            return services;
        }

        services.AddOptions<DatabaseOptions>()
            .Bind(configuration.GetSection(DatabaseOptions.SectionName))
            .Configure(options =>
            {
                if (string.IsNullOrWhiteSpace(options.ConnectionString))
                {
                    options.ConnectionString = configuration.GetConnectionString(DatabaseOptions.ConnectionStringName) ?? string.Empty;
                }
            })
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IAuditActorAccessor, SystemAuditActorAccessor>();
        services.AddSingleton<AuditingInterceptor>();
        services.AddHostedService<MigrationRunner>();

        services.AddOptions<SampleDataOptions>()
            .Bind(configuration.GetSection(SampleDataOptions.SectionName))
            .Configure(options => options.Issuer ??= NonBlank(configuration["WebApp:OidcAuthority"]) ?? NonBlank(configuration["Oidc:Authority"]))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<SampleDataOptions>, SampleDataOptionsValidator>();
        services.AddSingleton<SampleDataRunner>();

        services.AddOptions<OutboxOptions>()
            .Bind(configuration.GetSection(OutboxOptions.SectionName))
            .Validate(o => o.IsValid(), "Outbox: PollInterval, BatchSize (1-1000), MaxAttempts (1-100) and retry delays must be valid.")
            .ValidateOnStart();
        services.AddModuleDbContext<OutboxDbContext>(configuration, OutboxDbContext.SchemaName, migrationOrder: -10);
        services.AddSingleton<OutboxDispatcher>();
        services.AddHostedService(sp => sp.GetRequiredService<OutboxDispatcher>());
        return services;
    }

    private static string? NonBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
