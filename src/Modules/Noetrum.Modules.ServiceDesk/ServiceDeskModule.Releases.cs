using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Noetrum.Authorization;
using Noetrum.Modules.ServiceDesk.Api;

namespace Noetrum.Modules.ServiceDesk;

public static partial class ServiceDeskModule
{
    private static void MapReleases(IEndpointRouteBuilder api)
    {
        var releases = api.MapGroup("/releases").WithTags("Releases");

        releases.MapGet("/", ReleaseEndpoints.List)
            .WithName("ListReleases")
            .WithSummary("Releases: those still to come by planned start, then the finished ones, newest first. At most 200.")
            .RequirePermission(CorePermissions.ReleasesRead);

        releases.MapPost("/", ReleaseEndpoints.Create)
            .WithName("CreateRelease")
            .WithSummary("Create a release. Add its changes afterwards.")
            .RequirePermission(CorePermissions.ReleasesManage);

        releases.MapGet("/{id:guid}", ReleaseEndpoints.Get)
            .WithName("GetRelease")
            .WithSummary("A release with the changes in it that you can read, and how many others there are.")
            .RequirePermission(CorePermissions.ReleasesRead);

        releases.MapPut("/{id:guid}", ReleaseEndpoints.Update)
            .WithName("UpdateRelease")
            .WithSummary("Replace a release's details; its changes stay. Requires If-Match.")
            .RequirePermission(CorePermissions.ReleasesManage);

        releases.MapDelete("/{id:guid}", ReleaseEndpoints.Delete)
            .WithName("DeleteRelease")
            .WithSummary("Delete a release. Its changes stay as they are. Requires If-Match.")
            .RequirePermission(CorePermissions.ReleasesManage);

        releases.MapPut("/{id:guid}/changes/{changeId:guid}", ReleaseEndpoints.AddChange)
            .WithName("AddReleaseChange")
            .WithSummary("Put a change you can read in the release. A change can be in one release.")
            .RequirePermission(CorePermissions.ReleasesManage);

        releases.MapDelete("/{id:guid}/changes/{changeId:guid}", ReleaseEndpoints.RemoveChange)
            .WithName("RemoveReleaseChange")
            .WithSummary("Take a change you can read out of the release.")
            .RequirePermission(CorePermissions.ReleasesManage);

        api.MapGet("/work-items/{id:guid}/release", ReleaseEndpoints.OfWorkItem)
            .WithTags("Releases")
            .WithName("GetWorkItemRelease")
            .WithSummary("The release a change is in, or null.")
            .RequirePermission(CorePermissions.ReleasesRead);
    }
}
