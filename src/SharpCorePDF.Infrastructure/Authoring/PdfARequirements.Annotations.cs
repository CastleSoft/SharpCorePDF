using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Infrastructure.Authoring;

// The annotation check: the actions it carries, its appearance and that appearance's resources.
internal static partial class PdfARequirements
{
    /// <summary>Checks one annotation: its actions, its appearance and the resources of its appearance.</summary>
    /// <param name="check">The state of the requirements walk.</param>
    /// <param name="value">The annotation, possibly as a reference.</param>
    /// <param name="where">The description of what carries the annotation, used in the report.</param>
    private static void CheckAnnotation(
        RequirementCheck check,
        PdfObject value,
        string where)
    {
        if (check.Reader.ResolveDictionary(value) is not { } annotation)
        {
            return;
        }

        var subtype = annotation.GetName(SubtypeEntry) ?? "annotation";
        var description = $"the {subtype} of {where}";
        var profileName = check.ProfileName;

        CheckAnnotationTypeAndFlags(check, annotation, description, profileName);
        CheckAnnotationActions(check, annotation, description, profileName);

        if (annotation.Get("AP") is null)
        {
            // What requires an appearance, and what exempts a descriptor from it, is the parts' difference here.
            // Parts 2 to 4 require one on every annotation that draws (6.3.3-1) with the clause's own
            // exceptions; part 1 requires one on a form field's widget (6.9-2) and on nothing else — its 6.5.3
            // asks what a stated appearance must look like, not that one is stated.
            var required = check.Profile == PdfAProfile.PdfA1B
                ? PdfAAnnotationRules.IsWidget(annotation)
                : !PdfAAnnotationRules.IsExemptFromAppearance(check.Reader, annotation, check.Profile);

            if (required)
            {
                check.Unsatisfied.Add($"{description} has no appearance stream, which {profileName} requires.");
            }

            return;
        }

        CheckAnnotationAppearance(check, annotation, description, profileName);
    }

    private static void CheckAnnotationTypeAndFlags(
        RequirementCheck check,
        PdfDictionary annotation,
        string description,
        string profileName)
    {
        if (annotation.GetName(SubtypeEntry) is { } type && !PdfAAnnotationRules.PermitsType(check.Profile, type))
        {
            check.Unsatisfied.Add($"{description} is of a type {profileName} does not permit.");
        }

        if (PdfAAnnotationRules.IsHidden(annotation, check.Profile))
        {
            // Clearing a flag that hides the annotation would put on the page something nobody saw.
            check.Unsatisfied.Add($"{description} is hidden by its flags, which {profileName} forbids; the writer does not change what a viewer shows.");
        }
        else if (PdfAAnnotationRules.NeedsPrintFlag(annotation, check.Profile))
        {
            check.Repairable.Add($"the flags of {description} did not set the Print bit {profileName} requires; the writer set it.");
        }
    }

    private static void CheckAnnotationActions(
        RequirementCheck check,
        PdfDictionary annotation,
        string description,
        string profileName)
    {
        if (PdfAAnnotationRules.IsWidget(annotation))
        {
            // A widget carries no action in an archival document: the form is read without running anything.
            if (annotation.ContainsKey("A") || annotation.ContainsKey("AA"))
            {
                check.Removable.Add($"the action of {description}, which {profileName} does not let a widget carry");
            }
        }
        else
        {
            CheckAction(check.Reader, annotation.Get("A"), description, check.Profile, check.Unsatisfied);
            CheckActionDictionary(
                check.Reader,
                check.Reader.ResolveDictionary(annotation.Get("AA")),
                description,
                check.Profile,
                check.Unsatisfied);
        }
    }

    private static void CheckAnnotationAppearance(
        RequirementCheck check,
        PdfDictionary annotation,
        string description,
        string profileName)
    {
        if (check.Reader.ResolveDictionary(annotation.Get("AP")) is not { } appearances)
        {
            return;
        }

        // 6.3.3-2, and part 1's 6.5.3-4: the appearance dictionary holds the normal appearance only. A /D or
        // /R appearance is a second drawing of the annotation that the profile does not allow.
        foreach (var key in appearances.Entries
            .Select(entry => entry.Key)
            .Where(key => !string.Equals(key, "N", StringComparison.Ordinal)))
        {
            check.Unsatisfied.Add(
                $"the appearance dictionary of {description} holds an entry '{key}' other than /N, which {profileName} forbids.");
        }

        // 6.3.3-3, and part 1's 6.5.3-5: a button states one appearance per state, so its normal appearance
        // is a dictionary; a single stream leaves the states undefined.
        if (PdfAAnnotationRules.IsWidget(annotation)
            && string.Equals(annotation.GetName("FT"), "Btn", StringComparison.Ordinal)
            && check.Reader.Resolve(appearances.Get("N")) is PdfStream)
        {
            check.Unsatisfied.Add(
                $"{description} is a button whose normal appearance is a single stream, where {profileName} requires one appearance per state.");
        }

        CheckStreams(check, appearances.Get("N"), $"the appearance of {description}");
    }

}
