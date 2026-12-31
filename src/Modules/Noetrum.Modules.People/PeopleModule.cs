using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Noetrum.Authorization;
using Noetrum.Modules.People.Api;
using Noetrum.Modules.People.Application;
using Noetrum.Modules.People.Contracts;
using Noetrum.Modules.People.Data;
using Noetrum.Persistence;
using Noetrum.Persistence.SampleData;

namespace Noetrum.Modules.People;

/// <summary>People and groups: who callers are, which teams they belong to, provisioned from sign-ins.</summary>
public static class PeopleModule
{
    public static IServiceCollection AddPeopleModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<PeopleDbContext>(configuration, PeopleDbContext.SchemaName, migrationOrder: 15);
        services.AddOptions<PeopleOptions>()
            .Bind(configuration.GetSection(PeopleOptions.SectionName))
            .Validate(o => o.IsValid(), "People: ClaimSyncInterval must be between 0 and 1 day and claim types must be set.")
            .ValidateOnStart();

        services.AddHttpContextAccessor();
        services.TryAddScoped<PersonProvisioner>();
        services.TryAddScoped<HttpCurrentPerson>();
        services.TryAddScoped<ICurrentPerson>(sp => sp.GetRequiredService<HttpCurrentPerson>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAccountStatusSource, HttpCurrentPerson>(sp => sp.GetRequiredService<HttpCurrentPerson>()));
        services.TryAddScoped<DirectoryService>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<ISampleDataLoader, PeopleSampleData>());
        services.TryAddScoped<IDirectory>(sp => sp.GetRequiredService<DirectoryService>());
        services.TryAddScoped<IContactDirectory>(sp => sp.GetRequiredService<DirectoryService>());
        services.TryAddScoped<ISignInDirectory>(sp => sp.GetRequiredService<DirectoryService>());
        services.TryAddScoped<PeopleService>();
        services.TryAddScoped<DirectorySyncService>();
        services.TryAddScoped<ListColumnService>();
        return services;
    }

    public static IEndpointRouteBuilder MapPeopleEndpoints(this IEndpointRouteBuilder api)
    {
        var people = api.MapGroup("/people").WithTags("People");

        people.MapGet("/me", PeopleEndpoints.Me)
            .WithName("GetMyPerson")
            .WithSummary("The caller's person record and groups. Created on first sign-in.")
            .AllowAnyAuthenticatedUser();

        people.MapGet("/", PeopleEndpoints.Search)
            .WithName("SearchPeople")
            .WithSummary("Search people by display name.")
            .RequirePermission(CorePermissions.PeopleRead);

        people.MapGet("/directory", PeopleEndpoints.ListDirectoryPeople)
            .WithName("ListDirectoryPeople")
            .WithSummary("Integrations only: the people this integration keeps current from a directory, a page at a time, to find those the directory no longer has.")
            .RequirePermission(CorePermissions.PeopleManage);

        people.MapPost("/directory", PeopleEndpoints.SyncDirectoryPeople)
            .WithName("SyncDirectoryPeople")
            .WithSummary("Integrations only: create, update or deactivate up to 100 people from a directory, by the subject they sign in with. "
                + "Entries are applied in order and are independent; each result is created, updated, unchanged or failed (with errors). "
                + "Send managers before the people who report to them. A manager set by an administrator is kept.")
            .RequirePermission(CorePermissions.PeopleManage);

        people.MapGet("/names", PeopleEndpoints.GetNames)
            .WithName("GetPeopleNames")
            .WithSummary("The names of up to 100 people, by id (repeat the id parameter). Ids nobody has are left out.")
            .RequirePermission(CorePermissions.PeopleRead);

        people.MapGet("/{id:guid}", PeopleEndpoints.GetPerson)
            .WithName("GetPerson")
            .WithSummary("A person and their groups.")
            .RequirePermission(CorePermissions.PeopleRead);

        people.MapPut("/{id:guid}/manager", PeopleEndpoints.SetManager)
            .WithName("SetPersonManager")
            .WithSummary("Set or clear who a person reports to, which approval policies can use. Not for yourself, in either role. Idempotent.")
            .RequirePermission(CorePermissions.PeopleManage);

        var groups = api.MapGroup("/groups").WithTags("People");

        groups.MapGet("/", PeopleEndpoints.ListGroups)
            .WithName("ListGroups")
            .WithSummary("All groups.")
            .RequirePermission(CorePermissions.PeopleRead);

        groups.MapGet("/{id:guid}", PeopleEndpoints.GetGroup)
            .WithName("GetGroup")
            .WithSummary("A group and its members.")
            .RequirePermission(CorePermissions.PeopleRead);

        groups.MapPost("/", PeopleEndpoints.CreateGroup)
            .WithName("CreateGroup")
            .WithSummary("Create a group, optionally linked to an identity provider group.")
            .RequirePermission(CorePermissions.GroupsManage);

        groups.MapPut("/{id:guid}/directory-members", PeopleEndpoints.SyncDirectoryMembers)
            .WithName("SyncDirectoryGroupMembers")
            .WithSummary("Integrations only: replace the synced members of a group linked to an identity provider group. Members an administrator added are kept. Idempotent.")
            .RequirePermission(CorePermissions.GroupsManage);

        groups.MapPut("/{id:guid}/members/{personId:guid}", PeopleEndpoints.AddMember)
            .WithName("AddGroupMember")
            .WithSummary("Add a person to a group. Idempotent.")
            .RequirePermission(CorePermissions.GroupsManage);

        groups.MapDelete("/{id:guid}/members/{personId:guid}", PeopleEndpoints.RemoveMember)
            .WithName("RemoveGroupMember")
            .WithSummary("Remove a manually added member.")
            .RequirePermission(CorePermissions.GroupsManage);

        var columns = api.MapGroup("/me/list-columns").WithTags("People");

        columns.MapGet("/", PeopleEndpoints.GetListColumns)
            .WithName("GetMyListColumns")
            .WithSummary("The columns the caller chose for each list; null for the default ones, which are included.")
            .AllowAnyAuthenticatedUser();

        columns.MapPut("/{list}", PeopleEndpoints.ChooseListColumns)
            .WithName("ChooseMyListColumns")
            .WithSummary("Choose the caller's columns for a list, or go back to the default ones.")
            .AllowAnyAuthenticatedUser();

        api.MapPut("/list-columns/{list}", PeopleEndpoints.ChooseDefaultListColumns).WithTags("People")
            .WithName("ChooseDefaultListColumns")
            .WithSummary("Choose a list's columns for everyone who hasn't chosen their own, or go back to the ones that come with the web app.")
            .RequirePermission(CorePermissions.MetadataManage);

        return api;
    }
}
