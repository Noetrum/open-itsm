using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Noetrum.Modules.ServiceDesk.Application;
using static Noetrum.Modules.ServiceDesk.Api.WorkItemEndpoints;

namespace Noetrum.Modules.ServiceDesk.Api;

internal static class ChatEndpoints
{
    public static async Task<Results<Ok<WorkItemChatDto>, ValidationProblem, ProblemHttpResult>> Get(Guid id, ChatService service, CancellationToken cancellationToken, int after = 0) =>
        ToOk(await service.GetAsync(id, after, cancellationToken));

    public static async Task<Results<Ok<WorkItemChatDto>, ValidationProblem, ProblemHttpResult>> Start(
        Guid id, ChatMessageRequest request, ChatService service, CancellationToken cancellationToken) =>
        ToOk(await service.StartAsync(id, request, cancellationToken));

    public static async Task<Results<Ok<WorkItemChatDto>, ValidationProblem, ProblemHttpResult>> Accept(Guid id, ChatService service, CancellationToken cancellationToken) =>
        ToOk(await service.AcceptAsync(id, cancellationToken));

    public static async Task<Results<Ok<WorkItemChatDto>, ValidationProblem, ProblemHttpResult>> Send(
        Guid id, ChatMessageRequest request, ChatService service, CancellationToken cancellationToken) =>
        ToOk(await service.SendAsync(id, request, cancellationToken));

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> Seen(Guid id, ChatSeenRequest request, ChatService service, CancellationToken cancellationToken) =>
        ToNoContent(await service.SeenAsync(id, request, cancellationToken));

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> End(Guid id, ChatService service, CancellationToken cancellationToken) =>
        ToNoContent(await service.EndAsync(id, cancellationToken));

    public static async Task<Ok<MyChatsDto>> ListMine(ChatService service, CancellationToken cancellationToken) => TypedResults.Ok(await service.ListMineAsync(cancellationToken));

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> BecomeAvailable(ChatService service, CancellationToken cancellationToken) =>
        ToNoContent(await service.BecomeAvailableAsync(cancellationToken));

    public static async Task<NoContent> StopBeingAvailable(ChatService service, CancellationToken cancellationToken)
    {
        await service.StopBeingAvailableAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    public static async Task<Ok<IReadOnlyList<GroupRefDto>>> ListTeams(ChatService service, CancellationToken cancellationToken) => TypedResults.Ok(await service.ListTeamsAsync(cancellationToken));

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> AddTeam(Guid groupId, ChatService service, CancellationToken cancellationToken) =>
        ToNoContent(await service.SetTeamAsync(groupId, isOn: true, cancellationToken));

    public static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> RemoveTeam(Guid groupId, ChatService service, CancellationToken cancellationToken) =>
        ToNoContent(await service.SetTeamAsync(groupId, isOn: false, cancellationToken));

    private static Results<NoContent, ValidationProblem, ProblemHttpResult> ToNoContent(WorkItemError? error) => error is null ? TypedResults.NoContent() : ToProblem<NoContent>(error);

    private static Results<Ok<WorkItemChatDto>, ValidationProblem, ProblemHttpResult> ToOk(WorkItemResult<WorkItemChatDto> result) =>
        result.Value is { } value ? TypedResults.Ok(value) : ToProblem<Ok<WorkItemChatDto>>(result.Error ?? WorkItemError.NotFound);
}
