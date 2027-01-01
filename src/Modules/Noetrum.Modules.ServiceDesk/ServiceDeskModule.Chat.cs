using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Noetrum.Authorization;
using Noetrum.Modules.ServiceDesk.Api;

namespace Noetrum.Modules.ServiceDesk;

public static partial class ServiceDeskModule
{
    private static void MapChat(IEndpointRouteBuilder api)
    {
        var chat = api.MapGroup("/work-items/{id:guid}/chat").WithTags("Live chat");

        chat.MapGet("/", ChatEndpoints.Get)
            .WithName("GetWorkItemChat")
            .WithSummary("The work item's latest chat, its messages after number 'after', and whether you can start or answer one. Poll it while a chat is open.")
            .RequirePermission(CorePermissions.WorkItemsRead);

        chat.MapPost("/", ChatEndpoints.Start)
            .WithName("StartChat")
            .WithSummary("Start a chat on your own incident or request with a first message, when someone of its team is available.")
            .RequirePermission(CorePermissions.WorkItemsComment);

        chat.MapPost("/accept", ChatEndpoints.Accept)
            .WithName("AcceptChat")
            .WithSummary("Answer a waiting chat. The first to accept gets it, and the work item too when it's in one of their groups and has no assignee.")
            .RequirePermission(CorePermissions.WorkItemsChat);

        chat.MapPost("/messages", ChatEndpoints.Send)
            .WithName("SendChatMessage")
            .WithSummary("Send a message in a chat you take part in. It's kept as a public note.")
            .RequirePermission(CorePermissions.WorkItemsComment);

        chat.MapPut("/seen", ChatEndpoints.Seen)
            .WithName("MarkChatSeen")
            .WithSummary("Say which message you've seen last. Repeat it at least every minute: someone not heard of for 3 minutes has left the chat.")
            .RequirePermission(CorePermissions.WorkItemsComment);

        chat.MapPost("/end", ChatEndpoints.End)
            .WithName("EndChat")
            .WithSummary("End a chat you take part in. Its messages stay on the work item.")
            .RequirePermission(CorePermissions.WorkItemsComment);

        api.MapGet("/me/chats", ChatEndpoints.ListMine)
            .WithTags("Live chat")
            .WithName("ListMyChats")
            .WithSummary("The chats you're answering, those waiting that you can answer, and whether you're available.")
            .RequirePermission(CorePermissions.WorkItemsChat);

        api.MapPut("/me/chat-availability", ChatEndpoints.BecomeAvailable)
            .WithTags("Live chat")
            .WithName("BecomeAvailableForChat")
            .WithSummary("Be available for chats for the next 3 minutes. Repeat it to stay available.")
            .RequirePermission(CorePermissions.WorkItemsChat);

        api.MapDelete("/me/chat-availability", ChatEndpoints.StopBeingAvailable)
            .WithTags("Live chat")
            .WithName("StopBeingAvailableForChat")
            .WithSummary("Stop being available for chats. Those you're answering go on.")
            .RequirePermission(CorePermissions.WorkItemsChat);

        var teams = api.MapGroup("/chat-teams").WithTags("Live chat");

        teams.MapGet("/", ChatEndpoints.ListTeams)
            .WithName("ListChatTeams")
            .WithSummary("The groups that requesters can chat with.")
            .RequirePermission(CorePermissions.QueuesManage);

        teams.MapPut("/{groupId:guid}", ChatEndpoints.AddTeam)
            .WithName("AddChatTeam")
            .WithSummary("Let requesters chat with a group about the work items assigned to it.")
            .RequirePermission(CorePermissions.QueuesManage);

        teams.MapDelete("/{groupId:guid}", ChatEndpoints.RemoveTeam)
            .WithName("RemoveChatTeam")
            .WithSummary("Stop new chats with a group. Open ones go on.")
            .RequirePermission(CorePermissions.QueuesManage);
    }
}
