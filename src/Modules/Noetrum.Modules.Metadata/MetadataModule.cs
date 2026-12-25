using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Noetrum.Authorization;
using Noetrum.Expressions;
using Noetrum.Modules.Metadata.Api;
using Noetrum.Modules.Metadata.Application;
using Noetrum.Modules.Metadata.Data;
using Noetrum.Modules.Metadata.Validation;
using Noetrum.Persistence;

namespace Noetrum.Modules.Metadata;

/// <summary>Types, fields and business rules: the extensibility model every record-owning module builds on.</summary>
public static class MetadataModule
{
    public static IServiceCollection AddMetadataModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<MetadataDbContext>(configuration, MetadataDbContext.SchemaName, migrationOrder: 10);
        services.TryAddSingleton(_ => JsonLogicEvaluator.CreateDefault());
        services.TryAddSingleton<RecordValidator>();
        services.TryAddSingleton<TypeRegistry>();
        services.TryAddScoped<MetadataService>();
        services.TryAddSingleton<ITypeSchemaService, TypeSchemaService>();
        return services;
    }

    public static IEndpointRouteBuilder MapMetadataEndpoints(this IEndpointRouteBuilder api)
    {
        var types = api.MapGroup("/types").WithTags("Metadata");

        // Schemas are needed by every form, so any signed-in user may read them.
        types.MapGet("/", MetadataEndpoints.ListTypes)
            .WithName("ListTypes")
            .WithSummary("All core and admin-defined types.")
            .AllowAnyAuthenticatedUser();

        types.MapGet("/{key}", MetadataEndpoints.GetTypeByKey)
            .WithName("GetType")
            .WithSummary("A type with its inherited fields and effective rules.")
            .AllowAnyAuthenticatedUser();

        types.MapPost("/{key}/validate", MetadataEndpoints.ValidateRecord)
            .WithName("ValidateRecord")
            .WithSummary("Dry-run validation of a record against a type's fields and rules. Nothing is saved.")
            .AllowAnyAuthenticatedUser();

        types.MapPost("/", MetadataEndpoints.CreateType)
            .WithName("CreateType")
            .WithSummary("Create a type deriving from a core or admin-defined type.")
            .RequirePermission(CorePermissions.MetadataManage);

        types.MapPost("/{key}/fields", MetadataEndpoints.AddField)
            .WithName("AddField")
            .WithSummary("Add an extension field to a type (inherited by derived types).")
            .RequirePermission(CorePermissions.MetadataManage);

        types.MapPost("/{key}/rules", MetadataEndpoints.AddRule)
            .WithName("AddRule")
            .WithSummary("Add, override or disable a validation rule on a type.")
            .RequirePermission(CorePermissions.RulesManage);

        return api;
    }
}
