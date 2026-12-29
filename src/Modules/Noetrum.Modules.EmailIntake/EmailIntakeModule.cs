using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Noetrum.Authorization;
using Noetrum.Modules.EmailIntake.Api;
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
                "EmailIntake settings are invalid: PollInterval 5s-1h, BatchSize 1-100, MaxMessagesPerSenderPerHour 1-1000, Retention at least 1 day, valid IgnoreSenders and AllowedSenderDomains; each mailbox needs a unique key, a unique valid address, a type key and either Graph (TenantId, ClientId, ClientSecret, with https URLs ending in /) or Imap (Host, Port, Security Tls or StartTls, Username, Password, Folder) with its own SenderVerification; Enabled needs at least one mailbox and allowed sender domain.")
            .ValidateOnStart();

        services.AddHttpClient(GraphMailboxClient.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(30));
        services.TryAddSingleton<GraphMailboxClient>();

        // Scoped: the worker reads each mailbox in its own scope, and the IMAP connection lasts as long as that scope.
        services.TryAddSingleton<IImapConnector, ImapConnector>();
        services.TryAddScoped<ImapMailboxClient>();
        services.TryAddScoped<IMailboxClient, MailboxClientSelector>();
        services.TryAddScoped<EmailIntakeProcessor>();
        services.TryAddSingleton<EmailIntakeWorker>();
        services.AddHostedService(sp => sp.GetRequiredService<EmailIntakeWorker>());
        return services;
    }

    public static IEndpointRouteBuilder MapEmailIntakeEndpoints(this IEndpointRouteBuilder api)
    {
        // The log holds senders and subjects, so it's for those who already read the audit trail.
        api.MapGet("/email-intake/messages", EmailIntakeEndpoints.List)
            .WithName("ListEmailIntakeMessages")
            .WithTags("Email intake")
            .WithSummary("Processed inbound messages, newest first: what each became (created, replied, ignored, rejected, failed) and why. "
                + "Kept for the retention period (EmailIntake:Retention).")
            .RequirePermission(CorePermissions.AuditRead);

        return api;
    }
}
