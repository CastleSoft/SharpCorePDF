using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Infrastructure.Authoring;

// The action checks: one action and the chain an additional-actions dictionary can carry.
internal static partial class PdfARequirements
{
    /// <summary>Checks one action.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="value">The action, possibly as a reference.</param>
    /// <param name="where">The description of what carries the action, used in the report.</param>
    /// <param name="profile">The profile the document would be written for.</param>
    /// <param name="unsatisfied">The list that receives the requirements that are not met.</param>
    private static void CheckAction(
        PdfFileReader reader,
        PdfObject? value,
        string where,
        PdfAProfile profile,
        List<string> unsatisfied)
    {
        // An action names the one that runs after it in /Next, as one action or an array of them, so a
        // forbidden action is as often the second link of a chain as the first. The dictionaries are
        // compared by identity: the reader hands back the same instance for the same object, which is what
        // ends a chain that leads back to itself.
        var seen = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<(PdfObject? Action, int Depth)>();

        pending.Push((value, 0));

        while (pending.Count > 0)
        {
            var (current, depth) = pending.Pop();

            if (depth > MaxActionChain || reader.ResolveDictionary(current) is not { } action || !seen.Add(action))
            {
                continue;
            }

            var kind = action.GetName("S");

            if (kind is not null && ForbiddenActions.Contains(kind))
            {
                unsatisfied.Add($"{where} carries a '{kind}' action, which {PdfAProfileRules.Name(profile)} forbids.");
            }
            else if (string.Equals(kind, "Named", StringComparison.Ordinal)
                && !StandardNamedActions.Contains(action.GetName("N") ?? string.Empty))
            {
                unsatisfied.Add(
                    $"{where} carries the named action '{action.GetName("N") ?? "(none)"}', which {PdfAProfileRules.Name(profile)} forbids: only NextPage, PrevPage, FirstPage and LastPage are allowed.");
            }

            switch (reader.Resolve(action.Get("Next")))
            {
                case PdfDictionary next:
                    pending.Push((next, depth + 1));
                    break;

                case PdfArray chain:
                    foreach (var item in chain.Items)
                    {
                        pending.Push((item, depth + 1));
                    }

                    break;
            }
        }
    }

    /// <summary>Checks every action of an additional-actions dictionary.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="dictionary">The additional-actions dictionary, or <see langword="null"/>.</param>
    /// <param name="where">The description of what carries the actions, used in the report.</param>
    /// <param name="profile">The profile the document would be written for.</param>
    /// <param name="unsatisfied">The list that receives the requirements that are not met.</param>
    private static void CheckActionDictionary(
        PdfFileReader reader,
        PdfDictionary? dictionary,
        string where,
        PdfAProfile profile,
        List<string> unsatisfied)
    {
        if (dictionary is null)
        {
            return;
        }

        foreach (var entry in dictionary.Entries)
        {
            CheckAction(reader, entry.Value, where, profile, unsatisfied);
        }
    }

}
