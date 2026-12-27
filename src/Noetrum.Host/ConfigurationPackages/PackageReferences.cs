using System.Text.Json;
using System.Text.Json.Nodes;
using Noetrum.Authorization;
using Noetrum.Modules.Integrations.Contracts;
using Noetrum.Modules.People.Contracts;

namespace Noetrum.Host.ConfigurationPackages;

/// <summary>
/// Translates references to groups, people and webhooks between this environment's ids and names that mean the same in
/// another environment. Looks each one up once per request.
/// </summary>
internal sealed class PackageReferences(IDirectory directory, IContactDirectory contacts, IWebhookTargets webhooks, ICurrentCaller currentCaller)
{
    public const string GroupPrefix = "@group:";
    public const string PersonPrefix = "@person:";

    private readonly Dictionary<Guid, string?> _groupKeys = [];
    private readonly Dictionary<Guid, string?> _emails = [];
    private readonly Dictionary<string, (Guid Id, string? Problem)> _groupIds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (Guid Id, string? Problem)> _personIds = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<WebhookTarget>? _webhooks;

    public async Task<string?> NameGroupAsync(Guid? id, CancellationToken cancellationToken) =>
        id is { } group ? await GroupKeyAsync(group, cancellationToken) ?? group.ToString() : null;

    public async Task<string?> NamePersonAsync(Guid? id, CancellationToken cancellationToken) =>
        id is { } person ? await EmailAsync(person, cancellationToken) ?? person.ToString() : null;

    public async Task<string?> NameWebhookAsync(Guid? id, CancellationToken cancellationToken)
    {
        if (id is not { } webhook)
        {
            return null;
        }

        _webhooks ??= await webhooks.ListAsync(cancellationToken);
        var name = _webhooks.FirstOrDefault(w => w.Id == webhook)?.Name;
        return name is not null && _webhooks.Count(w => w.Name == name) == 1 ? name : webhook.ToString();
    }

    /// <summary>A copy of the JSON with the ids of groups and people replaced by <c>@group:</c> and <c>@person:</c> names.</summary>
    public Task<JsonNode?> NameInAsync(JsonNode? json, CancellationToken cancellationToken) =>
        ReplaceTextAsync(json, async text =>
        {
            if (!Guid.TryParseExact(text, "D", out var id))
            {
                return text;
            }

            return await GroupKeyAsync(id, cancellationToken) is { } key ? GroupPrefix + key
                : await EmailAsync(id, cancellationToken) is { } email ? PersonPrefix + email
                : text;
        });

    /// <summary>
    /// The id of the group with this key. One that can't be found is added to <paramref name="problems"/> and becomes an
    /// empty id, which never equals a stored one.
    /// </summary>
    public async Task<Guid?> FindGroupAsync(string? reference, string field, List<string> problems, CancellationToken cancellationToken) =>
        string.IsNullOrWhiteSpace(reference) ? null : Found(await GroupIdAsync(reference.Trim(), cancellationToken), field, problems);

    /// <summary>The id of the one active person whose verified email address this is; otherwise as <see cref="FindGroupAsync"/>.</summary>
    public async Task<Guid?> FindPersonAsync(string? reference, string field, List<string> problems, CancellationToken cancellationToken) =>
        string.IsNullOrWhiteSpace(reference) ? null : Found(await PersonIdAsync(reference.Trim(), cancellationToken), field, problems);

    public async Task<Guid?> FindWebhookAsync(string? reference, string field, List<string> problems, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(reference))
        {
            return null;
        }

        // The automation API checks ids itself.
        if (Guid.TryParseExact(reference, "D", out var id))
        {
            return id;
        }

        _webhooks ??= await webhooks.ListAsync(cancellationToken);
        var matches = _webhooks.Where(w => w.Name == reference).ToList();
        return Found(
            matches.Count switch
            {
                1 => (matches[0].Id, null),
                0 => (Guid.Empty, $"No webhook named '{reference}' accepts automation calls here. Create it and subscribe it to automation.webhook first."),
                _ => (Guid.Empty, $"Several webhooks here are named '{reference}'. Rename them so the name is unique."),
            },
            field,
            problems);
    }

    /// <summary>A copy of the JSON with <c>@group:</c> and <c>@person:</c> names replaced by ids.</summary>
    public Task<JsonNode?> FindInAsync(JsonNode? json, string field, List<string> problems, CancellationToken cancellationToken) =>
        ReplaceTextAsync(json, async text =>
        {
            var (id, problem) = text.StartsWith(GroupPrefix, StringComparison.Ordinal) ? await GroupIdAsync(text[GroupPrefix.Length..], cancellationToken)
                : text.StartsWith(PersonPrefix, StringComparison.Ordinal) ? await PersonIdAsync(text[PersonPrefix.Length..], cancellationToken)
                : (Guid.Empty, null);
            if (problem is not null)
            {
                problems.Add($"{field}: {problem}");
            }

            return id == Guid.Empty ? text : id.ToString();
        });

    private static Guid Found((Guid Id, string? Problem) match, string field, List<string> problems)
    {
        if (match.Problem is { } problem)
        {
            problems.Add($"{field}: {problem}");
        }

        return match.Id;
    }

    private async Task<string?> GroupKeyAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!_groupKeys.TryGetValue(id, out var key))
        {
            key = (await directory.GetGroupsAsync([id], cancellationToken)).GetValueOrDefault(id)?.Key;
            _groupKeys[id] = key;
        }

        return key;
    }

    /// <summary>
    /// The person's address, if importing it here would find the same person and the caller may see it: as in the
    /// people API, only holders of <c>people.manage</c> see other people's addresses.
    /// </summary>
    private async Task<string?> EmailAsync(Guid id, CancellationToken cancellationToken)
    {
        if (_emails.TryGetValue(id, out var known))
        {
            return known;
        }

        string? email = null;
        if ((await currentCaller.GetAsync(cancellationToken)).Permissions.Has(CorePermissions.PeopleManage)
            && (await contacts.GetContactsAsync([id], cancellationToken)).GetValueOrDefault(id)?.Email is { Length: > 0 } address
            && (await PersonIdAsync(address, cancellationToken)).Id == id)
        {
            email = address;
        }

        _emails[id] = email;
        return email;
    }

    private async Task<(Guid Id, string? Problem)> GroupIdAsync(string reference, CancellationToken cancellationToken)
    {
        if (!_groupIds.TryGetValue(reference, out var match))
        {
            if (Guid.TryParseExact(reference, "D", out var id))
            {
                match = await GroupKeyAsync(id, cancellationToken) is null ? (id, $"No group has the id {id} here. Name the group by its key.") : (id, null);
            }
            else
            {
                match = await directory.FindGroupByKeyAsync(reference, cancellationToken) is { } group
                    ? (group.Id, null)
                    : (Guid.Empty, $"No group has the key '{reference}' here. Create it first.");
            }

            _groupIds[reference] = match;
        }

        return match;
    }

    private async Task<(Guid Id, string? Problem)> PersonIdAsync(string reference, CancellationToken cancellationToken)
    {
        if (_personIds.TryGetValue(reference, out var match))
        {
            return match;
        }

        if (Guid.TryParseExact(reference, "D", out var id))
        {
            match = (await directory.GetPeopleAsync([id], cancellationToken)).ContainsKey(id)
                ? (id, null)
                : (id, $"No person has the id {id} here. Name the person by their email address.");
        }
        else
        {
            // Naming someone can make them an approver, so only an address known to be theirs counts.
            var matches = await contacts.FindActivePeopleByEmailAsync(reference, cancellationToken);
            match = matches switch
            {
                [{ Verified: true } person] => (person.Id, null),
                [] => (Guid.Empty, $"No active person here has the email address '{reference}'. People are added when they first sign in."),
                [_] => (Guid.Empty, $"The email address '{reference}' isn't verified here."),
                _ => (Guid.Empty, $"Several people here have the email address '{reference}'."),
            };
        }

        _personIds[reference] = match;
        return match;
    }

    private static async Task<JsonNode?> ReplaceTextAsync(JsonNode? node, Func<string, Task<string>> replace)
    {
        switch (node)
        {
            case null:
                return null;
            case JsonObject source:
                var target = new JsonObject();
                foreach (var (key, value) in source)
                {
                    target[key] = await ReplaceTextAsync(value, replace);
                }

                return target;
            case JsonArray source:
                var items = new JsonArray();
                foreach (var value in source)
                {
                    items.Add(await ReplaceTextAsync(value, replace));
                }

                return items;
            default:
                return node.GetValueKind() == JsonValueKind.String ? JsonValue.Create(await replace(node.GetValue<string>())) : node.DeepClone();
        }
    }
}
