using Noetrum.Modules.Metadata.Domain;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.Metadata.Application;

/// <summary>Rules every lifecycle must follow, checked when a lifecycle is saved and when its status list changes.</summary>
internal static class LifecycleChecks
{
    /// <summary>Returns the first problem with a lifecycle over <paramref name="statuses"/>, or <c>null</c> if it's sound.</summary>
    public static (string Field, string Message)? Validate(
        ListSnapshot statuses,
        string? initialStatus,
        IReadOnlyDictionary<string, IReadOnlyList<string>> transitions)
    {
        var uncategorised = statuses.Values.Where(v => v.StateCategory is null).Select(v => v.Key).ToList();
        if (uncategorised.Count > 0)
        {
            return ("statusListKey", $"Every value of '{statuses.Key}' needs a state category to be used as statuses. Missing on: {string.Join(", ", uncategorised)}.");
        }

        if (initialStatus is null || !statuses.TryGet(initialStatus, out var initial))
        {
            return ("initialStatus", $"The initial status must be a value of '{statuses.Key}'.");
        }

        if (!initial.IsActive)
        {
            return ("initialStatus", $"The initial status '{initialStatus}' is inactive.");
        }

        if (initial.StateCategory is StateCategory.Resolved or StateCategory.Closed)
        {
            return ("initialStatus", $"The initial status '{initialStatus}' is in the {initial.StateCategory} category; new records must start open.");
        }

        foreach (var (from, targets) in transitions)
        {
            if (!statuses.TryGet(from, out _))
            {
                return ("transitions", $"'{from}' is not a value of '{statuses.Key}'.");
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var to in targets ?? [])
            {
                if (to is null || !statuses.TryGet(to, out _))
                {
                    return ("transitions", $"'{from}' moves to '{to}', which is not a value of '{statuses.Key}'.");
                }

                if (to == from)
                {
                    return ("transitions", $"'{from}' can't move to itself.");
                }

                if (!seen.Add(to))
                {
                    return ("transitions", $"'{from}' lists '{to}' more than once.");
                }
            }
        }

        return null;
    }

    /// <summary>Statuses reachable from the initial status (including it), following transitions into active statuses only.</summary>
    public static IReadOnlySet<string> Reachable(LifecycleSnapshot lifecycle)
    {
        var reached = new HashSet<string>(StringComparer.Ordinal) { lifecycle.InitialStatus };
        var pending = new Queue<string>([lifecycle.InitialStatus]);
        while (pending.TryDequeue(out var from))
        {
            foreach (var to in lifecycle.NextStatuses(from))
            {
                if (lifecycle.Statuses.TryGet(to, out var value) && value.IsActive && reached.Add(to))
                {
                    pending.Enqueue(to);
                }
            }
        }

        return reached;
    }
}
