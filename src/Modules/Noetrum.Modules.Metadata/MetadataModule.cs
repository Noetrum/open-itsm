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
using Noetrum.Modules.Metadata.Rules;
using Noetrum.Modules.Metadata.Validation;
using Noetrum.Persistence;

namespace Noetrum.Modules.Metadata;

/// <summary>Types, fields, business rules, value lists and lifecycles: the extensibility model every record-owning module builds on.</summary>
public static class MetadataModule
{
    public static IServiceCollection AddMetadataModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<MetadataDbContext>(configuration, MetadataDbContext.SchemaName, migrationOrder: 10);
        services.TryAddSingleton(_ => JsonLogicEvaluator.CreateDefault());
        services.TryAddSingleton<RecordValidator>();
        services.TryAddSingleton<RuleEngine>();
        services.TryAddSingleton<TypeRegistry>();
        services.TryAddScoped<MetadataService>();
        services.TryAddScoped<ValueListService>();
        services.TryAddScoped<LifecycleService>();
        services.TryAddScoped<MetadataPackageService>();
        services.TryAddSingleton<ITypeSchemaService, TypeSchemaService>();
        services.TryAddSingleton<ITypeCatalog, TypeCatalog>();
        services.TryAddSingleton<ISearchFieldCatalog, SearchFieldCatalog>();
        services.TryAddSingleton<IValueListReader, ValueListReader>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IStartupSeed, ValueListAdditions>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IStartupSeed, BuiltInCiFields>());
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
            .WithSummary("Run a type's rules over a record and validate the result, as a save would. Nothing is saved.")
            .AllowAnyAuthenticatedUser();

        // The type itself lists the rules in effect; this adds the ones switched off, which only matter to whoever manages rules.
        types.MapGet("/{key}/rules", MetadataEndpoints.ListRules)
            .WithName("ListRules")
            .WithSummary("Rules declared on this type itself, including overrides that switch an inherited rule off.")
            .RequirePermission(CorePermissions.RulesManage);

        types.MapGet("/{key}/rules/{ruleKey}", MetadataEndpoints.GetRule)
            .WithName("GetRule")
            .WithSummary("A rule as declared on this type (including disabled overrides), with its ETag.")
            .AllowAnyAuthenticatedUser();

        types.MapPost("/", MetadataEndpoints.CreateType)
            .WithName("CreateType")
            .WithSummary("Create a type deriving from a core or admin-defined type.")
            .RequirePermission(CorePermissions.MetadataManage);

        types.MapPost("/{key}/fields", MetadataEndpoints.AddField)
            .WithName("AddField")
            .WithSummary("Add an extension field to a type (inherited by derived types).")
            .RequirePermission(CorePermissions.MetadataManage);

        types.MapGet("/{key}/definition", MetadataEndpoints.GetTypeDefinition)
            .WithName("GetTypeDefinition")
            .WithSummary("An admin-defined type as declared, without what it inherits, with its ETag.")
            .RequirePermission(CorePermissions.MetadataManage);

        types.MapPut("/{key}/definition", MetadataEndpoints.UpdateType)
            .WithName("UpdateType")
            .WithSummary("Change an admin-defined type's name and description. Requires If-Match with the definition's ETag.")
            .RequirePermission(CorePermissions.MetadataManage);

        types.MapGet("/{key}/fields/{fieldKey}", MetadataEndpoints.GetField)
            .WithName("GetField")
            .WithSummary("A field as declared on this type, with its ETag.")
            .RequirePermission(CorePermissions.MetadataManage);

        types.MapPut("/{key}/fields/{fieldKey}", MetadataEndpoints.UpdateField)
            .WithName("UpdateField")
            .WithSummary("Change a field's label, help text, requirement, options, order or longest text. Requires If-Match with the field's ETag.")
            .RequirePermission(CorePermissions.MetadataManage);

        types.MapPost("/{key}/rules", MetadataEndpoints.AddRule)
            .WithName("AddRule")
            .WithSummary("Add a rule to a type, or override or disable an inherited one.")
            .RequirePermission(CorePermissions.RulesManage);

        types.MapPut("/{key}/rules/{ruleKey}", MetadataEndpoints.UpdateRule)
            .WithName("UpdateRule")
            .WithSummary("Replace a rule's definition. Requires If-Match with the rule's ETag.")
            .RequirePermission(CorePermissions.RulesManage);

        types.MapDelete("/{key}/rules/{ruleKey}", MetadataEndpoints.DeleteRule)
            .WithName("DeleteRule")
            .WithSummary("Delete a rule declared on this type; an inherited rule it overrode applies again. Requires If-Match.")
            .RequirePermission(CorePermissions.RulesManage);

        // Draft rules are admin-authored expressions, so trying one needs the same permission as saving it.
        types.MapPost("/{key}/rules/dry-run", MetadataEndpoints.DryRunRules)
            .WithName("DryRunRules")
            .WithSummary("Run a type's rules, optionally with an unsaved draft rule, over a sample record. Nothing is saved.")
            .RequirePermission(CorePermissions.RulesManage);

        types.MapGet("/{key}/lifecycle", MetadataEndpoints.GetLifecycle)
            .WithName("GetLifecycle")
            .WithSummary("A type's effective lifecycle: its own, an ancestor's, or the built-in default. Has an ETag only when declared on this type.")
            .AllowAnyAuthenticatedUser();

        types.MapPut("/{key}/lifecycle", MetadataEndpoints.SetLifecycle)
            .WithName("SetLifecycle")
            .WithSummary("Give a type its own lifecycle, or replace it (then If-Match is required). Derived types inherit it.")
            .RequirePermission(CorePermissions.MetadataManage);

        types.MapDelete("/{key}/lifecycle", MetadataEndpoints.DeleteLifecycle)
            .WithName("DeleteLifecycle")
            .WithSummary("Remove a type's own lifecycle so it inherits again. Requires If-Match.")
            .RequirePermission(CorePermissions.MetadataManage);

        var lists = api.MapGroup("/lists").WithTags("Metadata");

        lists.MapGet("/", MetadataEndpoints.ListValueLists)
            .WithName("ListValueLists")
            .WithSummary("All built-in and admin-defined value lists.")
            .AllowAnyAuthenticatedUser();

        lists.MapGet("/{key}", MetadataEndpoints.GetValueList)
            .WithName("GetValueList")
            .WithSummary("A value list with its values and where it is used. Admin-defined lists have an ETag.")
            .AllowAnyAuthenticatedUser();

        lists.MapPost("/", MetadataEndpoints.CreateValueList)
            .WithName("CreateValueList")
            .WithSummary("Create a value list for choice fields or lifecycle statuses.")
            .RequirePermission(CorePermissions.MetadataManage);

        lists.MapPut("/{key}", MetadataEndpoints.UpdateValueList)
            .WithName("UpdateValueList")
            .WithSummary("Replace a list's name, description and values. Values can be relabelled or deactivated, never removed. Requires If-Match.")
            .RequirePermission(CorePermissions.MetadataManage);

        lists.MapPost("/{key}/rename", MetadataEndpoints.RenameValueList)
            .WithName("RenameValueList")
            .WithSummary("Change an admin-defined list's key; fields and lifecycles that use it move with it. Requires If-Match.")
            .RequirePermission(CorePermissions.MetadataManage);

        lists.MapDelete("/{key}", MetadataEndpoints.DeleteValueList)
            .WithName("DeleteValueList")
            .WithSummary("Delete a value list no field or lifecycle uses. Requires If-Match.")
            .RequirePermission(CorePermissions.MetadataManage);

        return api;
    }
}
