using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Noetrum.Client;
using Noetrum.Client.Models;
using Noetrum.Connectors.Core;

namespace Noetrum.Connectors.Chat;

/// <summary>Reads the events a channel hasn't seen, and posts the ones it wants.</summary>
internal sealed partial class ChannelRelay(
    NoetrumClient noetrum,
    ChatSender sender,
    ChannelStateStore states,
    IOptions<ChatOptions> chatOptions,
    IOptions<NoetrumOptions> noetrumOptions,
    TimeProvider timeProvider,
    ILogger<ChannelRelay> logger)
{
    private const int PageSize = 200;

    private static readonly Dictionary<ChatEvent, string> EventTypes = new()
    {
        [ChatEvent.Created] = "workitem.created",
        [ChatEvent.Assigned] = "workitem.updated",
        [ChatEvent.StatusChanged] = "workitem.state_changed",
        [ChatEvent.NoteAdded] = "workitem.note_added",
        [ChatEvent.ApprovalRequested] = "workitem.approval_requested",
        [ChatEvent.ApprovalCompleted] = "workitem.approval_completed",
    };

    /// <returns>How many messages were posted.</returns>
    public async Task<int> RunAsync(ChannelOptions channel, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(channel);
        var state = await states.FindAsync(channel.Name, cancellationToken);
        if (state is null)
        {
            // A new channel hears about what happens from now on, not the feed's whole history.
            state = new ChannelState(0, timeProvider.GetUtcNow(), []);
            await states.SaveAsync(channel.Name, state, cancellationToken);
            LogAdded(logger, channel.Name);
        }

        var posted = 0;
        var types = string.Join(',', channel.Wanted.Select(e => EventTypes[e]).Distinct(StringComparer.Ordinal));
        for (var more = true; more;)
        {
            var page = await noetrum.Api.V1.Events.GetAsync(
                request =>
                {
                    request.QueryParameters.After = state.Cursor;
                    request.QueryParameters.Limit = PageSize;
                    request.QueryParameters.Types = types;
                },
                cancellationToken);
            foreach (var evt in page?.Events ?? [])
            {
                if (evt.Id is not { } id || state.Done.Contains(id, StringComparer.Ordinal))
                {
                    continue;
                }

                if (await PostAsync(channel, state.Since, evt, cancellationToken))
                {
                    posted++;
                    state = state with { Done = [.. state.Done, id] };
                    await states.SaveAsync(channel.Name, state, cancellationToken);
                }
            }

            more = page?.HasMore == true;
            if (page?.Cursor is { } cursor && cursor > state.Cursor)
            {
                state = state with { Cursor = cursor, Done = [] };
                await states.SaveAsync(channel.Name, state, cancellationToken);
            }
            else
            {
                more = false;
            }
        }

        return posted;
    }

    /// <returns>Whether a message was sent (or refused for good), so it mustn't be sent again.</returns>
    private async Task<bool> PostAsync(ChannelOptions channel, DateTimeOffset since, CloudEventDto evt, CancellationToken cancellationToken)
    {
        var options = chatOptions.Value;
        if (evt.Time is not { } time || time < since || time < timeProvider.GetUtcNow() - options.MaxAge || Read(evt) is not { } happened || !channel.Wanted.Contains(happened.Kind))
        {
            return false;
        }

        if (await FindItemAsync(happened.ItemId, cancellationToken) is not { } item || !Matches(channel, item))
        {
            return false;
        }

        var web = options.WebUrl ?? noetrumOptions.Value.Url!;
        var message = ChatMessage.Create(happened.Kind, item, happened.ApprovalStatus, channel.ShowTitle, web.AbsoluteUri.EndsWith('/') ? web : new Uri($"{web.AbsoluteUri}/"));
        await sender.SendAsync(channel, message, cancellationToken);
        return true;
    }

    private static (ChatEvent Kind, Guid ItemId, string? ApprovalStatus)? Read(CloudEventDto evt)
    {
        var data = evt.Data?.Values;
        if (!Guid.TryParse(Text(data?["id"]), CultureInfo.InvariantCulture, out var id))
        {
            return null;
        }

        var kind = EventTypes.Where(e => e.Value == evt.Type).Select(e => (ChatEvent?)e.Key).SingleOrDefault();
        return kind switch
        {
            null => null,
            ChatEvent.Assigned when data!["changedFields"] is not JsonArray fields || !fields.Any(f => Text(f) == "assignmentGroupId") => null,
            // A live chat would fill the channel, a post for each line.
            ChatEvent.NoteAdded when Text(data!["chatId"]) is not null => null,
            _ => (kind.Value, id, Text(data!["status"])),
        };
    }

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary>The item, or null when it's gone or this connector may not read it.</summary>
    private async Task<WorkItemDto?> FindItemAsync(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            return await noetrum.Api.V1.WorkItems[id].GetAsync(cancellationToken: cancellationToken);
        }
        catch (ProblemDetails ex) when (ex.ResponseStatusCode == 404)
        {
            LogUnreadable(logger, id);
            return null;
        }
    }

    private static bool Matches(ChannelOptions channel, WorkItemDto item) =>
        (channel.Groups.Count == 0 || (item.AssignmentGroup?.Key is { } group && channel.Groups.Contains(group, StringComparer.OrdinalIgnoreCase)))
        && (channel.Types.Count == 0 || channel.Types.Contains(item.TypeKey, StringComparer.OrdinalIgnoreCase) || channel.Types.Contains(item.CoreTypeKey, StringComparer.OrdinalIgnoreCase))
        && (channel.Priority is not { } least || item.Priority <= least);

    [LoggerMessage(EventId = 310, Level = LogLevel.Information, Message = "Channel {Channel} is new; it gets what happens from now on")]
    private static partial void LogAdded(ILogger logger, string channel);

    [LoggerMessage(EventId = 311, Level = LogLevel.Debug, Message = "Work item {WorkItemId} can't be read; no message about it")]
    private static partial void LogUnreadable(ILogger logger, Guid workItemId);
}
