using Noetrum.Modules.Metadata.Domain;

namespace Noetrum.Modules.Metadata.Application;

/// <summary>Configuration advice for a resolved type. Warnings never block a save.</summary>
internal static class TypeWarnings
{
    public const string HiddenRequiredField = "hidden_required_field";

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

        return warnings;
    }
}
