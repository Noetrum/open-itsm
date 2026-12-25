using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Noetrum.Persistence;

namespace Noetrum.Api.Conventions.Idempotency;

public static class IdempotencyServiceCollectionExtensions
{
    public static IServiceCollection AddIdempotency(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<IdempotencyOptions>()
            .Bind(configuration.GetSection(IdempotencyOptions.SectionName))
            .Validate(o => o.IsValid(), "Idempotency: Retention (up to 30 days), InProgressTimeout (below Retention) and size limits must be positive.")
            .ValidateOnStart();
        services.AddModuleDbContext<IdempotencyDbContext>(configuration, IdempotencyDbContext.SchemaName, migrationOrder: -5);
        services.AddSingleton<IdempotencyCleanup>();
        services.AddHostedService(sp => sp.GetRequiredService<IdempotencyCleanup>());
        return services;
    }

    /// <summary>Place after <c>UseAuthorization</c> so unauthorized requests never reserve a key.</summary>
    public static IApplicationBuilder UseIdempotency(this IApplicationBuilder app) =>
        app.UseMiddleware<IdempotencyMiddleware>();
}
