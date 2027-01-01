using SharpCorePDF.Domain.ValueObjects;
using SharpCorePDF.Infrastructure.Pdf;

namespace SharpCorePDF.Infrastructure.Authoring;

// The overprint rules: what a content stream paints while the overprint mode is one.
internal static partial class PdfAContentChecks
{
    /// <summary>The operators that paint with the fill colour, the stroke colour, or both.</summary>
    private static readonly HashSet<string> FillPainters = new(StringComparer.Ordinal)
    {
        "f", "F", "f*", "Tj", "TJ", "'", "\"",
    };

    /// <summary>The operators that paint the stroke.</summary>
    private static readonly HashSet<string> StrokePainters = new(StringComparer.Ordinal) { "S", "s" };

    /// <summary>The operators that paint both.</summary>
    private static readonly HashSet<string> BothPainters = new(StringComparer.Ordinal) { "B", "B*", "b", "b*" };

    /// <summary>The part of the graphics state the overprint clauses read.</summary>
    private sealed class OverprintState
    {
        /// <summary>Gets or sets a value stating whether the fill colour overprints.</summary>
        public bool FillOverprints { get; set; }

        /// <summary>Gets or sets a value stating whether the stroke colour overprints.</summary>
        public bool StrokeOverprints { get; set; }

        /// <summary>Gets or sets the overprint mode, which one means the overprint depends on the colour.</summary>
        public int Mode { get; set; }

        /// <summary>Gets or sets a value stating whether the fill colour space is an ICCBased CMYK one.</summary>
        public bool FillIccCmyk { get; set; }

        /// <summary>Gets or sets a value stating whether the stroke colour space is an ICCBased CMYK one.</summary>
        public bool StrokeIccCmyk { get; set; }

        /// <summary>Copies the state, which <c>q</c> saves.</summary>
        /// <returns>An independent copy.</returns>
        public OverprintState Copy() => new()
        {
            FillOverprints = FillOverprints,
            StrokeOverprints = StrokeOverprints,
            Mode = Mode,
            FillIccCmyk = FillIccCmyk,
            StrokeIccCmyk = StrokeIccCmyk,
        };
    }

    /// <summary>Keeps the overprint state in step with the operators of a content stream, and judges what it paints.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="resources">The resources that apply to the content.</param>
    /// <param name="operation">The operator and its operands.</param>
    /// <param name="where">The description of the content, used in the report.</param>
    /// <param name="profile">The profile the document would be written for.</param>
    /// <param name="unsatisfied">The list that receives the requirements that are not met.</param>
    /// <param name="states">The stack of states, whose top is the state in force.</param>
    /// <remarks>
    /// ISO 19005-2 6.2.4.2-2 forbids overprint mode one where an ICCBased CMYK space overprints. The clause
    /// is stated over what a page paints: the corpus's conforming files set the same graphics state and then
    /// paint with the component that does not overprint (6-2-4-2-t02-pass-b paints a fill while only the
    /// stroke overprints), so a check that read the state alone would refuse them.
    /// </remarks>
    private static void TrackOverprint(
        PdfFileReader reader,
        PdfDictionary? resources,
        PdfContentOperation operation,
        string where,
        PdfAProfile profile,
        List<string> unsatisfied,
        Stack<OverprintState> states)
    {
        if (ApplyOverprintStateChange(reader, resources, operation, states))
        {
            return;
        }

        var state = states.Peek();

        if (state.Mode != 1)
        {
            return;
        }

        CheckOverprintPainting(state, operation.Operator, where, profile, unsatisfied);
    }

    private static bool ApplyOverprintStateChange(
        PdfFileReader reader,
        PdfDictionary? resources,
        PdfContentOperation operation,
        Stack<OverprintState> states)
    {
        var state = states.Peek();
        var name = operation.Operator;

        switch (name)
        {
            case "q":
                states.Push(state.Copy());
                return true;

            case "Q":
                if (states.Count > 1)
                {
                    states.Pop();
                }

                return true;

            case "gs" when operation.Names.Count > 0:
                ApplyExtGState(reader, resources, operation.Names[^1], state);
                return true;

            case "cs" or "CS" when operation.Names.Count > 0:
                var colour = IsIccBasedCmyk(reader, resources, operation.Names[^1]);

                if (name == "CS")
                {
                    state.StrokeIccCmyk = colour;
                }
                else
                {
                    state.FillIccCmyk = colour;
                }

                return true;

            case "k" or "K":
                if (name == "K")
                {
                    state.StrokeIccCmyk = false;
                }
                else
                {
                    state.FillIccCmyk = false;
                }

                return true;

            default:
                return false;
        }
    }

    private static void CheckOverprintPainting(
        OverprintState state,
        string name,
        string where,
        PdfAProfile profile,
        List<string> unsatisfied)
    {
        var fillOverprints = (FillPainters.Contains(name) || BothPainters.Contains(name))
            && state.FillOverprints && state.FillIccCmyk;
        var strokeOverprints = (StrokePainters.Contains(name) || BothPainters.Contains(name))
            && state.StrokeOverprints && state.StrokeIccCmyk;

        if (fillOverprints || strokeOverprints)
        {
            unsatisfied.Add(
                $"{where} paints overprinting with the overprint mode set to one in an ICCBased CMYK colour space, which {PdfAProfileRules.Name(profile)} forbids.");
        }
    }

    /// <summary>Applies the entries of a graphics state dictionary that the overprint clauses read.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="resources">The resources that name the state.</param>
    /// <param name="name">The name the <c>gs</c> operator states.</param>
    /// <param name="state">The state to change.</param>
    private static void ApplyExtGState(PdfFileReader reader, PdfDictionary? resources, string name, OverprintState state)
    {
        if (reader.ResolveDictionary(resources?.Get("ExtGState"))?.Get(name) is not { } value
            || reader.ResolveDictionary(value) is not { } dictionary)
        {
            return;
        }

        state.FillOverprints = dictionary.Get("op") == PdfBoolean.True;
        state.StrokeOverprints = dictionary.Get("OP") == PdfBoolean.True;
        state.Mode = (int)(dictionary.GetInteger("OPM") ?? 0);
    }

    /// <summary>Determines whether a colour space name selects an ICCBased space of four components.</summary>
    /// <param name="reader">The source document.</param>
    /// <param name="resources">The resources that may name the space.</param>
    /// <param name="name">The name the operator states.</param>
    /// <returns><see langword="true"/> when the space is an ICCBased profile with <c>/N</c> four.</returns>
    private static bool IsIccBasedCmyk(PdfFileReader reader, PdfDictionary? resources, string name)
    {
        var value = reader.ResolveDictionary(resources?.Get("ColorSpace"))?.Get(name) ?? new PdfName(name);

        return reader.Resolve(value) is PdfArray array
            && array.Items.Count > 1
            && reader.Resolve(array.Items[0]) is PdfName { Value: "ICCBased" }
            && reader.Resolve(array.Items[1]) is PdfStream stream
            && (stream.Dictionary.GetInteger("N") ?? 0) == 4;
    }
}
