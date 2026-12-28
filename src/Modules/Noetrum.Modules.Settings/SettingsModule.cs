using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Noetrum.Authorization;
using Noetrum.Modules.Settings.Api;
using Noetrum.Modules.Settings.Application;
using Noetrum.Modules.Settings.Contracts;
using Noetrum.Modules.Settings.Data;
using Noetrum.Persistence;

namespace Noetrum.Modules.Settings;

/// <summary>Settings administrators change while the app runs, such as limits. Other modules declare and read them through the contracts.</summary>
public static class SettingsModule
{
    public static IServiceCollection AddSettingsModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<SettingsDbContext>(configuration, SettingsDbContext.SchemaName, migrationOrder: 5);
        services.TryAddSingleton<SystemSettingCatalog>();
        services.TryAddScoped<ISystemSettings, SystemSettingsReader>();
        services.TryAddScoped<SystemSettingsService>();
        return services;
    }

    public static IEndpointRouteBuilder MapSettingsEndpoints(this IEndpointRouteBuilder api)
    {
        var settings = api.MapGroup("/settings").WithTags("Settings").RequirePermission(CorePermissions.SystemManage);

        settings.MapGet("/", SettingsEndpoints.List)
            .WithName("ListSystemSettings")
            .WithSummary("Every setting that can be changed while the app runs, by key, with its value, default and allowed range.");

        settings.MapGet("/{key}", SettingsEndpoints.Get)
            .WithName("GetSystemSetting")
            .WithSummary("A setting with its ETag.");

        settings.MapPut("/{key}", SettingsEndpoints.Update)
            .WithName("UpdateSystemSetting")
            .WithSummary("Save a setting's value, which then wins over server configuration. Requires If-Match. Applies at once.");

        settings.MapDelete("/{key}", SettingsEndpoints.Reset)
            .WithName("ResetSystemSetting")
            .WithSummary("Remove a setting's saved value, so its default applies again. Requires If-Match.");

        return api;
    }
}
