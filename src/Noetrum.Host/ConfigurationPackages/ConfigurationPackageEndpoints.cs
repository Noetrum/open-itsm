using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Noetrum.Authorization;
using Noetrum.Modules.Metadata.Application;

namespace Noetrum.Host.ConfigurationPackages;

internal static class ConfigurationPackageEndpoints
{
    public static IServiceCollection AddConfigurationPackages(this IServiceCollection services) => services
        .AddScoped<PackageReferences>()
        .AddScoped<PackageMapper>()
        .AddScoped<ConfigurationPackageService>();

    public static IEndpointRouteBuilder MapConfigurationPackageEndpoints(this IEndpointRouteBuilder api)
    {
        // The path is from when packages held only metadata. Sections other modules own need their permission as well.
        var packages = api.MapGroup("/metadata/package").WithTags("Metadata");

        packages.MapGet("/", Export)
            .WithName("ExportMetadataPackage")
            .WithSummary("Admin-defined configuration as one document, to keep under version control or import into another environment. "
                + "Holds the sections asked for, or else every section the caller may manage; the others are null.")
            .RequirePermission(CorePermissions.MetadataManage);

        packages.MapPost("/import", Import)
            .WithName("ImportMetadataPackage")
            .WithSummary("Import a package's configuration: all of it or, if anything conflicts or is invalid, none. With dryRun=true, only report what would happen. "
                + "Each section also needs the permission its own endpoints do.")
            .RequirePermission(CorePermissions.MetadataManage);

        return api;
    }

    public static async Task<Results<Ok<ConfigurationPackage>, ValidationProblem, ProblemHttpResult>> Export(
        [FromServices] ConfigurationPackageService service, ICurrentCaller currentCaller, CancellationToken cancellationToken, [FromQuery] string[]? sections = null)
    {
        var permissions = (await currentCaller.GetAsync(cancellationToken)).Permissions;
        if (sections is not { Length: > 0 })
        {
            var mayManage = PackageSections.Permissions.Where(s => permissions.Has(s.Value)).Select(s => s.Key).ToHashSet(StringComparer.Ordinal);
            return TypedResults.Ok(await service.ExportAsync(mayManage, cancellationToken));
        }

        if (sections.Any(s => !PackageSections.Permissions.ContainsKey(s)))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["sections"] = [$"Sections are {string.Join(", ", PackageSections.Permissions.Keys)}."] });
        }

        return Refuse(sections, permissions) is { } refused
            ? refused
            : TypedResults.Ok(await service.ExportAsync(sections.ToHashSet(StringComparer.Ordinal), cancellationToken));
    }

    /// <summary>200 when applied or for a dry run; 422 with the same report when the package was refused.</summary>
    public static async Task<Results<Ok<MetadataImportResult>, UnprocessableEntity<MetadataImportResult>, ValidationProblem, ProblemHttpResult>> Import(
        ConfigurationPackage package,
        [FromServices] ConfigurationPackageService service,
        ICurrentCaller currentCaller,
        CancellationToken cancellationToken,
        bool dryRun = false,
        string? mode = null)
    {
        // Parsed by hand so the accepted spellings are exactly "add" and "update", not numbers or other enum forms.
        PackageImportMode importMode;
        switch (mode?.Trim().ToUpperInvariant())
        {
            case null or "" or "ADD":
                importMode = PackageImportMode.Add;
                break;
            case "UPDATE":
                importMode = PackageImportMode.Update;
                break;
            default:
                return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["mode"] = ["Mode must be 'add' or 'update'."] });
        }

        var permissions = (await currentCaller.GetAsync(cancellationToken)).Permissions;
        if (Refuse(PackageSections.In(package), permissions) is { } refused)
        {
            return refused;
        }

        // Rules run on every save, so adding, overriding or disabling them needs rules.manage, as on the rules endpoints.
        if (package.Types?.Any(t => t?.Rules is { Count: > 0 }) == true && !permissions.Has(CorePermissions.RulesManage))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, detail: "The package has business rules; importing them needs rules.manage.");
        }

        var result = await service.ImportAsync(package, dryRun, importMode, cancellationToken);
        if (result.Error is { } error)
        {
            return error.Kind switch
            {
                MetadataErrorKind.Conflict => TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, detail: error.Errors.Values.First()[0]),
                _ => TypedResults.ValidationProblem(error.Errors),
            };
        }

        return result.Value!.Applied || dryRun ? TypedResults.Ok(result.Value) : TypedResults.UnprocessableEntity(result.Value);
    }

    private static ProblemHttpResult? Refuse(IEnumerable<string> sections, EffectivePermissions permissions)
    {
        var missing = sections.Where(s => !permissions.Has(PackageSections.Permissions[s])).Distinct(StringComparer.Ordinal).ToList();
        return missing.Count == 0
            ? null
            : TypedResults.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                detail: $"These sections need permissions you don't have: {string.Join(", ", missing.Select(s => $"{s} ({PackageSections.Permissions[s]})"))}.");
    }
}
