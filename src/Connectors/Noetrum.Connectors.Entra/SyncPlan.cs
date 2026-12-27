using System.Net.Mail;
using Noetrum.Client.Models;

namespace Noetrum.Connectors.Entra;

/// <summary>What one run sends to Noetrum: active people with managers first, then the people to deactivate.</summary>
/// <param name="Active">Everyone in scope, each after their manager.</param>
/// <param name="Inactive">Synced people who left the directory or the scope, and every disabled account (Noetrum ignores those it doesn't know).</param>
/// <param name="Deactivations">How many people synced earlier would lose access.</param>
/// <param name="BrokenLoops">People whose manager was left out because the directory has them reporting to themselves through others.</param>
internal sealed record SyncPlan(
    IReadOnlyList<DirectoryPersonEntry> Active, IReadOnlyList<DirectoryPersonEntry> Inactive, int Deactivations, IReadOnlyList<string> BrokenLoops)
{
    private const int DisplayNameMaxLength = 200;
    private const int EmailMaxLength = 320;

    /// <param name="users">Every user in the tenant.</param>
    /// <param name="group">Ids of the people to sync, or null for all.</param>
    /// <param name="synced">Subjects of the people this connector synced earlier that are still active.</param>
    public static SyncPlan Create(IReadOnlyList<EntraUser> users, IReadOnlySet<string>? group, bool includeGuests, IReadOnlyCollection<string> synced)
    {
        var inScope = users
            .Where(u => u.IsEnabled && (includeGuests || !u.IsGuest) && group?.Contains(u.Id) != false)
            .ToDictionary(u => u.Id, StringComparer.Ordinal);
        var (ordered, brokenLoops) = ManagersFirst(inScope);

        var leaving = synced.Where(s => !inScope.ContainsKey(s)).ToHashSet(StringComparer.Ordinal);
        var inactive = users.Where(u => !u.IsEnabled).Select(u => u.Id).Union(leaving, StringComparer.Ordinal);
        return new SyncPlan(
            ordered,
            [.. inactive.Select(id => new DirectoryPersonEntry { Subject = id, IsActive = false })],
            leaving.Count,
            brokenLoops);
    }

    private static (List<DirectoryPersonEntry> Ordered, List<string> BrokenLoops) ManagersFirst(Dictionary<string, EntraUser> users)
    {
        // A manager out of scope (a leaver, say) counts as none: approvals that need one are then refused, not misrouted.
        var managers = users.Values.ToDictionary(
            u => u.Id, u => u.ManagerId is { } m && m != u.Id && users.ContainsKey(m) ? m : null, StringComparer.Ordinal);
        var reports = managers.Where(m => m.Value is not null).ToLookup(m => m.Value!, m => m.Key, StringComparer.Ordinal);

        var ordered = new List<DirectoryPersonEntry>(users.Count);
        var brokenLoops = new List<string>();
        var placed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var top in managers.Where(m => m.Value is null).Select(m => m.Key))
        {
            PlaceTree(top);
        }

        // Whoever is left reports to a loop or is in one. Sorted, so every run breaks a loop at the same person.
        foreach (var id in managers.Keys.Order(StringComparer.Ordinal))
        {
            if (placed.Contains(id))
            {
                continue;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var current = id;
            while (seen.Add(current))
            {
                current = managers[current]!;
            }

            var loop = new List<string> { current };
            for (var next = managers[current]!; next != current; next = managers[next]!)
            {
                loop.Add(next);
            }

            var first = loop.Min(StringComparer.Ordinal)!;
            managers[first] = null;
            brokenLoops.Add(first);
            PlaceTree(first);
        }

        return (ordered, brokenLoops);

        void PlaceTree(string root)
        {
            var queue = new Queue<string>([root]);
            while (queue.TryDequeue(out var id))
            {
                if (!placed.Add(id))
                {
                    continue;
                }

                ordered.Add(ToEntry(users[id], managers[id]));
                foreach (var report in reports[id])
                {
                    queue.Enqueue(report);
                }
            }
        }
    }

    private static DirectoryPersonEntry ToEntry(EntraUser user, string? managerId)
    {
        var name = string.IsNullOrWhiteSpace(user.DisplayName) ? user.Id : user.DisplayName.Trim();
        var mail = user.Mail?.Trim();
        return new DirectoryPersonEntry
        {
            Subject = user.Id,
            IsActive = true,
            DisplayName = name.Length <= DisplayNameMaxLength ? name : name[..DisplayNameMaxLength],
            Email = mail is { Length: <= EmailMaxLength } && MailAddress.TryCreate(mail, out var parsed) && parsed.Address == mail ? mail : null,
            EmailVerified = false,
            ManagerSubject = managerId,
        };
    }
}
