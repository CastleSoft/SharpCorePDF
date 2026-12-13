using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Infrastructure.Authoring;

// The annotation check: the actions it carries, its appearance and that appearance's resources.
internal static partial class PdfARequirements
{
    /// <summary>Checks one annotation: its actions, its appearance and the resources of its appearance.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="value">The annotation, possibly as a reference.</param>
    /// <param name="where">The description of what carries the annotation, used in the report.</param>
    /// <param name="profile">The profile the document would be written for.</param>
    /// <param name="fonts">The fonts found so far, with whether each is embedded.</param>
    /// <param name="filterProblems">The list that receives the filters the profile forbids.</param>
    /// <param name="unsatisfied">The list that receives the requirements that are not met.</param>
    /// <param name="removable">The list that receives the features the writer removes.</param>
    /// <param name="repairable">The list that receives the entries the writer sets right.</param>
    /// <param name="visited">The objects already inspected.</param>
    private static void CheckAnnotation(
        PdfFileReader reader,
        PdfObject value,
        string where,
        PdfAProfile profile,
        Dictionary<string, bool> fonts,
        HashSet<string> filterProblems,
        List<string> unsatisfied,
        List<string> removable,
        List<string> repairable,
        HashSet<long> visited)
    {
        if (reader.ResolveDictionary(value) is not { } annotation)
        {
            return;
        }

        var subtype = annotation.GetName("Subtype") ?? "annotation";
        var description = $"the {subtype} of {where}";
        var profileName = PdfAProfileRules.Name(profile);

        if (annotation.GetName("Subtype") is { } type && !PdfAAnnotationRules.PermitsType(profile, type))
        {
            unsatisfied.Add($"{description} is of a type {profileName} does not permit.");
        }

        if (PdfAAnnotationRules.IsHidden(annotation, profile))
        {
            // Clearing a flag that hides the annotation would put on the page something nobody saw.
            unsatisfied.Add($"{description} is hidden by its flags, which {profileName} forbids; the writer does not change what a viewer shows.");
        }
        else if (PdfAAnnotationRules.NeedsPrintFlag(annotation, profile))
        {
            repairable.Add($"the flags of {description} did not set the Print bit {profileName} requires; the writer set it.");
        }

        if (PdfAAnnotationRules.IsWidget(annotation))
        {
            // A widget carries no action in an archival document: the form is read without running anything.
            if (annotation.ContainsKey("A") || annotation.ContainsKey("AA"))
            {
                removable.Add($"the action of {description}, which {profileName} does not let a widget carry");
            }
        }
        else
        {
            CheckAction(reader, annotation.Get("A"), description, profile, unsatisfied);
            CheckActionDictionary(reader, reader.ResolveDictionary(annotation.Get("AA")), description, profile, unsatisfied);
        }

        if (annotation.Get("AP") is null)
        {
            // A link or a popup may be carried without an appearance; every other annotation without
            // one is content a viewer would have to invent.
            if (!string.Equals(subtype, "Popup", StringComparison.Ordinal)
                && !string.Equals(subtype, "Link", StringComparison.Ordinal))
            {
                unsatisfied.Add(
                    $"{description} has no appearance stream, which {PdfAProfileRules.Name(profile)} requires.");
            }

            return;
        }

        if (reader.ResolveDictionary(annotation.Get("AP")) is { } appearances)
        {
            CheckStreams(
                reader,
                appearances.Get("N"),
                $"the appearance of {description}",
                profile,
                fonts,
                filterProblems,
                unsatisfied,
                visited);
        }
    }

}
