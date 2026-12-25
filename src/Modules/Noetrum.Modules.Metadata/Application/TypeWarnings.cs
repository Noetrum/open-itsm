using Noetrum.Modules.Metadata.Domain;
using Noetrum.SharedKernel.Domain;

namespace Noetrum.Modules.Metadata.Application;

/// <summary>Configuration advice for a resolved type. Warnings never block a save.</summary>
internal static class TypeWarnings
{
    public const string HiddenRequiredField = "hidden_required_field";
    public const string UnreachableStatus = "unreachable_status";
    public const string NoFinalStatus = "no_final_status";

    public static IReadOnlyList<TypeWarningDto> For(ResolvedType type)
    {
        var warnings = new List<TypeWarningDto>();
        foreach (var field in type.Fields.Where(f => f.IsRequired || f.RequiredWhen is not null))
        {
            var visibility = type.Rules.FirstOrDefault(r => r.Kind == RuleKind.Visible && r.FieldKey == field.Key);

            // A default fills the field on create, so hiding it can't leave the user stuck.
            var hasDefault = type.Rules.Any(r => r.Kind == RuleKind.Default && r.FieldKey == field.Key);
            if (visibility is not null && !hasDefault)
            {
                var when = field.IsRequired ? "is required" : "can be required";
                warnings.Add(new TypeWarningDto(
                    HiddenRequiredField,
                    $"'{field.Label}' {when} but rule '{visibility.RuleKey}' can hide it, so users may be unable to submit the form. Add a default, or make sure the field is visible whenever it is required.",
                    field.Key,
                    visibility.RuleKey));
            }
        }

        if (type.Lifecycle is { } lifecycle)
        {
            warnings.AddRange(ForLifecycle(lifecycle));
        }

        return warnings;
    }

    private static IEnumerable<TypeWarningDto> ForLifecycle(LifecycleSnapshot lifecycle)
    {
        var reachable = LifecycleChecks.Reachable(lifecycle);
        foreach (var status in lifecycle.Statuses.Values.Where(v => v.IsActive && !reachable.Contains(v.Key)))
        {
            yield return new TypeWarningDto(
                UnreachableStatus,
                $"Status '{status.Label}' can't be reached from '{lifecycle.InitialStatus}' (lifecycle of '{lifecycle.DeclaredOn}'). Add a transition into it, or deactivate it.",
                "status",
                null);
        }

        var canFinish = reachable.Any(k => lifecycle.Statuses.TryGet(k, out var v) && v.StateCategory is StateCategory.Resolved or StateCategory.Closed);
        if (!canFinish)
        {
            yield return new TypeWarningDto(
                NoFinalStatus,
                $"No resolved or closed status can be reached from '{lifecycle.InitialStatus}' (lifecycle of '{lifecycle.DeclaredOn}'), so records can never be finished.",
                "status",
                null);
        }
    }
}
