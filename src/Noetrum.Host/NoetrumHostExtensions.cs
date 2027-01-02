using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Options;
using Noetrum.Api.Conventions;
using Noetrum.Api.Conventions.Idempotency;
using Noetrum.Host.ConfigurationPackages;
using Noetrum.Host.ReportFiles;
using Noetrum.Modules.Access;
using Noetrum.Modules.Audit;
using Noetrum.Modules.Automation;
using Noetrum.Modules.Cmdb;
using Noetrum.Modules.EmailIntake;
using Noetrum.Modules.Integrations;
using Noetrum.Modules.Integrations.Web;
using Noetrum.Modules.Knowledge;
using Noetrum.Modules.Metadata;
using Noetrum.Modules.Notifications;
using Noetrum.Modules.People;
using Noetrum.Modules.ServiceDesk;
using Noetrum.Modules.Settings;
using Noetrum.Modules.Sla;
using Noetrum.Persistence.Auditing;
using Noetrum.ServiceDefaults;
using Scalar.AspNetCore;

namespace Noetrum.Host;

public static class NoetrumHostExtensions
{
    public const string CallerScheme = "Noetrum";

    public static WebApplicationBuilder AddNoetrum(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var services = builder.Services;
        var configuration = builder.Configuration;

        builder.AddServiceDefaults();

        services.AddSingleton(TimeProvider.System);
        services.AddHttpContextAccessor();
        services.AddSingleton<IAuditActorAccessor, HttpAuditActorAccessor>();
        services.AddApiConventions();
        services.AddExceptionHandler<UnusableTextExceptionHandler>();
        services.AddExceptionHandler<DuplicatePropertyExceptionHandler>();
        services.Configure<KestrelServerOptions>(kestrel => kestrel.AddServerHeader = false);
        services.AddIdempotency(configuration);
        services.AddOpenApi(options =>
        {
            // Any JSON value has no shape worth naming; inline, client generators see it as "anything", not as an empty object.
            options.CreateSchemaReferenceId = type => type.Type == typeof(JsonNode) ? null : OpenApiOptions.CreateDefaultSchemaReferenceId(type);
            options
                .AddDocumentTransformer<ApiDocumentTransformer>()
                .AddDocumentTransformer<SharedEnumSchemaTransformer>()
                .AddOperationTransformer<IdempotencyKeyOperationTransformer>()
                .AddOperationTransformer<ProblemResponsesOperationTransformer>()
                .AddSchemaTransformer<ProblemMessageSchemaTransformer>()
                .AddSchemaTransformer<JsonObjectSchemaTransformer>();
        });
        services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database", tags: [ServiceDefaultsExtensions.ReadyTag]);

        services.AddOptions<ApiDocsOptions>().BindConfiguration(ApiDocsOptions.SectionName);
        services.AddOptions<ForwardedHeadersSettings>()
            .BindConfiguration(ForwardedHeadersSettings.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddOptions<WebAppOptions>()
            .BindConfiguration(WebAppOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddOptions<OidcOptions>()
            .BindConfiguration(OidcOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // One entry point: API keys ("Bearer nk_...") go to the Integrations module's handler, everything else is a JWT.
        services.AddAuthentication(CallerScheme)
            .AddPolicyScheme(CallerScheme, "Token or API key", options =>
                options.ForwardDefaultSelector = context => ApiKeyAuthentication.IsApiKeyRequest(context) || ApiKeyAuthentication.ShouldAskForKey(context)
                    ? ApiKeyAuthentication.SchemeName
                    : JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<OidcOptions>>((jwt, oidc) =>
            {
                jwt.Authority = oidc.Value.Authority?.ToString();
                jwt.Audience = oidc.Value.Audience;
                jwt.RequireHttpsMetadata = oidc.Value.RequireHttpsMetadata;
                // Keep raw claim names ("sub", "groups", "roles") instead of legacy SOAP URIs.
                jwt.MapInboundClaims = false;
                jwt.TokenValidationParameters.NameClaimType = "name";
                jwt.TokenValidationParameters.RoleClaimType = "roles";
                jwt.TokenValidationParameters.ClockSkew = TimeSpan.FromMinutes(1);
            });

        // Modules
        services.AddAccessModule(configuration);
        services.AddAuditModule(configuration);
        services.AddAutomationModule(configuration);
        services.AddCmdbModule(configuration);
        services.AddEmailIntakeModule(configuration);
        services.AddIntegrationsModule(configuration);
        services.AddKnowledgeModule(configuration);
        services.AddMetadataModule(configuration);
        services.AddNotificationsModule(configuration);
        services.AddPeopleModule(configuration);
        services.AddServiceDeskModule(configuration);
        services.AddSettingsModule(configuration);
        services.AddSlaModule(configuration);
        services.AddConfigurationPackages();
        services.AddReportFiles();

        return builder;
    }

    public static WebApplication UseNoetrum(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var oidc = app.Services.GetRequiredService<IOptions<OidcOptions>>().Value;
        HostLog.Starting(app.Logger, app.Environment.EnvironmentName, oidc.Authority, oidc.Audience);

        // First, so everything after sees the real client address (only from trusted proxies).
        var forwarded = app.Services.GetRequiredService<IOptions<ForwardedHeadersSettings>>().Value;
        if (forwarded.TrustedProxies.Length > 0)
        {
            app.UseForwardedHeaders(forwarded.ToOptions());
            HostLog.TrustingProxies(app.Logger, forwarded.TrustedProxies);
        }

        app.UseExceptionHandler();
        app.UseStatusCodePages();
        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
        }

        app.UseMiddleware<SecurityHeadersMiddleware>();
        app.UseNoetrumWebApp();
        app.UseIntegrationsCors();
        app.UseAuthentication();
        app.UseIntegrationNetworkRules();
        app.UseIntegrationRateLimits();
        app.UseAuthorization();
        app.UseIdempotency();

        app.MapDefaultHealthEndpoints();

        if (app.Services.GetRequiredService<IOptions<ApiDocsOptions>>().Value.Enabled)
        {
            HostLog.DocsExposed(app.Logger);
            app.MapOpenApi().AllowAnonymous();
            app.MapScalarApiReference().AllowAnonymous();
        }

        var api = app.MapApiV1();
        api.MapAccessEndpoints();
        api.MapAuditEndpoints();
        api.MapAutomationEndpoints();
        api.MapCmdbEndpoints();
        api.MapEmailIntakeEndpoints();
        api.MapIntegrationsEndpoints();
        api.MapKnowledgeEndpoints();
        api.MapMetadataEndpoints();
        api.MapNotificationsEndpoints();
        api.MapPeopleEndpoints();
        api.MapServiceDeskEndpoints();
        api.MapSettingsEndpoints();
        api.MapSlaEndpoints();
        api.MapConfigurationPackageEndpoints();
        api.MapReportFileEndpoints();

        return app;
    }
}
