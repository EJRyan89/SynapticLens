using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core.Tests;

public class FieldSubstitutorTests
{
    #region Non-Public Data Members

    private readonly Hl7Parser _parser = new();
    private const string Adt =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A01|M1|P|2.5\rEVN|A01|20240101120000\rPID|1||1^^^MRN\rPV1|1|I|WARD^101^A\r";

    // PID-3 with two identifiers. No fixture anywhere had a repeating field, which is how the substitution
    // path destroyed them unnoticed.
    private const string AdtWithTwoPatientIds =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A01|M1|P|2.5\rEVN|A01|20240101120000\rPID|1||12345~98765^^^HOSP\rPV1|1|I|WARD^101^A";

    // Two OBX, so a path can name the second and a test can see the first was left alone.
    private const string Oru =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01|M1|P|2.5\rPID|||1^^^MRN\rOBR|1\rOBX|1|NM|HR||72\rOBX|2|NM|HR||72";

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void SubstitutesFieldAndReencodes()
    {
        ParsedMessage msg = _parser.Parse(Adt.Trim('\r'));
        (IReadOnlyList<ParsedMessage> result, IReadOnlyList<SubstitutionWarning> warnings) = new FieldSubstitutor().Apply([msg], [new FieldSubstitution("PV1.3", "ROOM_B")]);

        Assert.Empty(warnings);
        Assert.Equal("ROOM_B", result[0].Segment(Hl7Segments.Pv1)![3]);
    }

    /// <summary>
    /// A path naming a later occurrence writes that occurrence and leaves the others exactly as they were.
    /// </summary>
    [Fact]
    public void SubstitutesTheNamedOccurrenceOnly()
    {
        ParsedMessage msg = _parser.Parse(Oru);
        (IReadOnlyList<ParsedMessage> result, IReadOnlyList<SubstitutionWarning> warnings) =
            new FieldSubstitutor().Apply([msg], [new FieldSubstitution("OBX[2].5", "97")]);

        Assert.Empty(warnings);
        List<string[]> obx = result[0].Segments[Hl7Segments.Obx];
        Assert.Equal("72", obx[0][5]);
        Assert.Equal("97", obx[1][5]);
        Assert.Equal(
            [Hl7Segments.Msh, Hl7Segments.Pid, Hl7Segments.Obr, Hl7Segments.Obx, Hl7Segments.Obx],
            result[0].OrderedSegments.Select(s => s.Id));
    }

    /// <summary>
    /// An occurrence the message does not carry is skipped and reported by its full name, since "OBX not present"
    /// would be false of a message carrying two.
    /// </summary>
    [Fact]
    public void AnAbsentOccurrenceIsReportedByItsIndex()
    {
        ParsedMessage msg = _parser.Parse(Oru);
        (IReadOnlyList<ParsedMessage> result, IReadOnlyList<SubstitutionWarning> warnings) =
            new FieldSubstitutor().Apply([msg], [new FieldSubstitution("OBX[3].5", "16")]);

        SubstitutionWarning warning = Assert.Single(warnings);
        Assert.Contains("OBX[3]", warning.Detail, StringComparison.Ordinal);
        Assert.Same(msg, result[0]);
    }

    [Fact]
    public void SubstitutesAtComponentLevel()
    {
        ParsedMessage msg = _parser.Parse(Adt.Trim('\r'));
        (IReadOnlyList<ParsedMessage> result, IReadOnlyList<SubstitutionWarning> _) = new FieldSubstitutor().Apply([msg], [new FieldSubstitution("PV1.3.1", "ICU")]);
        Assert.Equal("ICU^101^A", result[0].Segment(Hl7Segments.Pv1)![3]);
    }

    /// <summary>
    /// Substituting into one repetition leaves the others alone.
    /// </summary>
    /// <remarks>
    /// The regression test for silent data loss. <c>ComputeFieldValue</c> split the field on the *component*
    /// separator, so a repeating field was rejoined without its later repetitions — substituting a patient id
    /// deleted every other identifier from the message being replayed. Reachable from the Simulator’s
    /// substitution inputs, and invisible: the message still parses, still sends, and is simply missing data.
    /// </remarks>
    [Fact]
    public void SubstitutingOneRepetitionKeepsTheOthers()
    {
        ParsedMessage msg = _parser.Parse(AdtWithTwoPatientIds);
        (IReadOnlyList<ParsedMessage> result, IReadOnlyList<SubstitutionWarning> _) =
            new FieldSubstitutor().Apply([msg], [new FieldSubstitution("PID.3.1", "NEWID")]);

        // Repetition 1 is the bare "12345"; the assigning authority belongs to repetition 2. Replacing the
        // first therefore leaves "98765^^^HOSP" untouched beside it.
        Assert.Equal("NEWID~98765^^^HOSP", result[0].Segment(Hl7Segments.Pid)![3]);
    }

    /// <summary>
    /// A path may name the repetition it means.
    /// </summary>
    [Fact]
    public void SubstitutesIntoANamedRepetition()
    {
        ParsedMessage msg = _parser.Parse(AdtWithTwoPatientIds);
        (IReadOnlyList<ParsedMessage> result, IReadOnlyList<SubstitutionWarning> _) =
            new FieldSubstitutor().Apply([msg], [new FieldSubstitution("PID.3[2].1", "NEWID")]);

        Assert.Equal("12345~NEWID^^^HOSP", result[0].Segment(Hl7Segments.Pid)![3]);
    }

    [Fact]
    public void MissingSegmentYieldsWarningAndIsSkipped()
    {
        ParsedMessage msg = _parser.Parse(Adt.Trim('\r'));
        (IReadOnlyList<ParsedMessage> _, IReadOnlyList<SubstitutionWarning> warnings) = new FieldSubstitutor().Apply([msg], [new FieldSubstitution("ZZZ.1", "x")]);
        Assert.Single(warnings, w => w.Path == "ZZZ.1");
    }

    #endregion
}
