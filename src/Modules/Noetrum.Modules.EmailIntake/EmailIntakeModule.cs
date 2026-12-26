using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Noetrum.Modules.EmailIntake.Application;
using Noetrum.Modules.EmailIntake.Data;
using Noetrum.Persistence;

namespace Noetrum.Modules.EmailIntake;

/// <summary>Email to ticket: reads mailboxes and raises work items or adds requesters' replies.</summary>
public static class EmailIntakeModule
{
    public static IServiceCollection AddEmailIntakeModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<EmailIntakeDbContext>(configuration, EmailIntakeDbContext.SchemaName, migrationOrder: 80);
        services.AddOptions<EmailIntakeOptions>()
            .BindConfiguration(EmailIntakeOptions.SectionName)
            .Validate(o => o.IsValid(),
                "EmailIntake settings are invalid: PollInterval 5s-1h, BatchSize 1-100, MaxMessagesPerSenderPerHour 1-1000, Retention at least 1 day, valid IgnoreSenders and AllowedSenderDomains; each mailbox needs a unique key, a unique valid address, a type key and Graph TenantId, ClientId, ClientSecret with https URLs ending in /; Enabled needs at least one mailbox and allowed sender domain.")
            .ValidateOnStart();

        services.AddHttpClient(GraphMailboxClient.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(30));
        services.TryAddSingleton<IMailboxClient, GraphMailboxClient>();
        services.TryAddScoped<EmailIntakeProcessor>();
        services.TryAddSingleton<EmailIntakeWorker>();
        services.AddHostedService(sp => sp.GetRequiredService<EmailIntakeWorker>());
        return services;
    }
}
