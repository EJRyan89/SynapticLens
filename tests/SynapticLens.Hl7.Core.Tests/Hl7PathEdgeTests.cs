using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core.Tests;

public class Hl7PathEdgeTests
{
    #region Non-Public Data Members

    /// <summary>
    /// An ADT whose PID carries three fields, the third being <c>X^Y&amp;Z</c> — two components, with two
    /// subcomponents in the second.
    /// </summary>
    /// <remarks>
    /// Small on purpose. Every level's last valid position is a single digit, so a test can address one past
    /// it without the reader counting.
    /// </remarks>
    private const string AdtWithSubcomponents =
        "MSH|^~\\&|A|B|C|D|20240101||ADT^A01|1|P|2.5\rPID|1||X^Y&Z";

    private readonly Hl7Parser _parser = new();

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Theory] // segment length must be 2..4; field/component/subcomponent must be numeric and >= 1
    [InlineData("A.1")] // segment too short (1)
    [InlineData("ABCDE.1")] // segment too long (5)
    [InlineData("PV1.1.2.3.4")] // too many parts (5)
    [InlineData("PV1.0")] // field 0
    [InlineData("PV1.1.0")] // component 0
    [InlineData("PV1.1.1.0")] // subcomponent 0
    [InlineData("PV1.1.x")] // non-numeric component
    [InlineData("PV1.1.1.x")] // non-numeric subcomponent
    [InlineData("PV1.0[2]")] // field 0, reached through the indexed branch rather than the plain one
    [InlineData("PV1.[2]")] // an index where the field number should be, so there is no field number at all
    public void RejectsOutOfRangeOrMalformedPaths(string path)
        => Assert.False(Hl7Path.TryParse(path, out _));

    [Theory] // boundary-valid segment lengths (2 and 4)
    [InlineData("PV.1")]
    [InlineData("ABCD.1")]
    public void AcceptsBoundaryValidSegmentLengths(string path)
        => Assert.True(Hl7Path.TryParse(path, out _));

    [Fact]
    public void ParsesComponentWithoutSubcomponent()
    {
        Assert.True(Hl7Path.TryParse("PID.5.2", out Hl7PathRef r));
        Assert.Equal(2, r.Component);
        Assert.Null(r.Subcomponent);
    }

    [Fact]
    public void GetReturnsNullPastEachLevel()
    {
        ParsedMessage msg = _parser.Parse(AdtWithSubcomponents);

        Assert.True(Hl7Path.TryParse("PID.99", out Hl7PathRef beyondField));
        Assert.Null(Hl7Path.Get(msg, beyondField)); // field index past the segment

        Assert.True(Hl7Path.TryParse("PID.3.9", out Hl7PathRef beyondComp));
        Assert.Null(Hl7Path.Get(msg, beyondComp)); // component past the field

        Assert.True(Hl7Path.TryParse("PID.3.2.9", out Hl7PathRef beyondSub));
        Assert.Null(Hl7Path.Get(msg, beyondSub)); // subcomponent past the component
    }

    /// <summary>
    /// One position past the end of a field, component or subcomponent list is absent, not an index error.
    /// </summary>
    /// <remarks>
    /// <see cref="GetReturnsNullPastEachLevel"/> addresses <em>far</em> past the end, which a bounds check
    /// written <c>&gt;</c> where it should be <c>&gt;=</c> answers correctly anyway. Exactly one past is the
    /// only position that tells the two apart: there the loose form indexes the array instead of answering.
    /// </remarks>
    [Fact]
    public void GetReturnsNullExactlyOnePastEachLevel()
    {
        ParsedMessage msg = _parser.Parse(AdtWithSubcomponents);

        Assert.True(Hl7Path.TryParse("PID.4", out Hl7PathRef pastLastField));
        Assert.Null(Hl7Path.Get(msg, pastLastField)); // PID-3 is the last field present

        Assert.True(Hl7Path.TryParse("PID.3.3", out Hl7PathRef pastLastComponent));
        Assert.Null(Hl7Path.Get(msg, pastLastComponent)); // "X^Y&Z" has two components

        Assert.True(Hl7Path.TryParse("PID.3.2.3", out Hl7PathRef pastLastSubcomponent));
        Assert.Null(Hl7Path.Get(msg, pastLastSubcomponent)); // "Y&Z" has two subcomponents
    }

    /// <summary>
    /// The lowest valid number at each level parses, and comes back as itself.
    /// </summary>
    /// <remarks>
    /// Each level is guarded by a <c>&gt;= 1</c> whose off-by-one form rejects exactly the value named here and
    /// nothing above it, so a suite that only ever addresses 2 and above cannot see the difference. The
    /// repetition case is the one to read twice: <c>[1]</c> names the repetition an unindexed path already
    /// addresses, so it is easy to leave untested precisely because it looks redundant.
    /// </remarks>
    [Theory]
    [InlineData("PV1.1[2]", 1, 2, null, null)] // field 1, through the indexed branch
    [InlineData("PV1.3[1]", 3, 1, null, null)] // repetition 1, named rather than defaulted
    [InlineData("PV1.3.1.1", 3, 1, 1, 1)] // component 1 and subcomponent 1
    public void ParsesTheLowestValidNumberAtEachLevel(
        string path,
        int field,
        int repetition,
        int? component,
        int? subcomponent)
    {
        Assert.True(Hl7Path.TryParse(path, out Hl7PathRef r));

        Assert.Equal(field, r.Field);
        Assert.Equal(repetition, r.Repetition);
        Assert.Equal(component, r.Component);
        Assert.Equal(subcomponent, r.Subcomponent);
    }

    [Fact]
    public void ResolvesSubcomponent()
    {
        ParsedMessage msg = _parser.Parse(AdtWithSubcomponents);
        Assert.True(Hl7Path.TryParse("PID.3.2.2", out Hl7PathRef r)); // "Y&Z" -> sub 2 = "Z"
        Assert.Equal("Z", Hl7Path.Get(msg, r));
    }

    [Fact]
    public void ComputeFieldValueGrowsComponents()
    {
        Assert.True(Hl7Path.TryParse("PID.3.4", out Hl7PathRef r)); // set component 4
        string updated = Hl7Path.ComputeFieldValue("A^B", r, "D", EncodingChars.Default);
        Assert.Equal("A^B^^D", updated); // grew to exactly 4 components, no trailing separator
    }

    [Fact]
    public void ComputeFieldValueGrowsSubcomponents()
    {
        Assert.True(Hl7Path.TryParse("PID.3.2.3", out Hl7PathRef r)); // set component 2, subcomponent 3
        string updated = Hl7Path.ComputeFieldValue("A^B", r, "C", EncodingChars.Default);
        Assert.Equal("A^B&&C", updated);
    }

    /// <summary>
    /// Writing into a field that is absent altogether builds it, rather than throwing.
    /// </summary>
    /// <remarks>
    /// A substitution names a path, not a message, so the field it addresses need not exist yet — which is why
    /// the parameter is nullable. Nothing exercised the null until now, so the empty-string fallback it maps to
    /// was carried by no test at all.
    /// </remarks>
    [Fact]
    public void ComputeFieldValueBuildsAnAbsentField()
    {
        Assert.True(Hl7Path.TryParse("PID.3.2", out Hl7PathRef r));

        Assert.Equal("^NEW", Hl7Path.ComputeFieldValue(null, r, "NEW", EncodingChars.Default));
    }

    /// <summary>
    /// Reads and writes address the first repetition unless one is named.
    /// </summary>
    /// <remarks>
    /// The write case is the regression: <c>ComputeFieldValue</c> split on the component separator alone, so
    /// a repeating field came back without its later repetitions. Silent data loss in a replay tool.
    /// </remarks>
    [Fact]
    public void RepetitionsAreAddressedAndPreserved()
    {
        ParsedMessage msg =
            _parser.Parse("MSH|^~\\&|A|B|C|D|20240101||ADT^A01|1|P|2.5\rPID|1||12345~98765^^^HOSP");

        // Read: unindexed is the first; [2] is the second; past the end is absent.
        Assert.True(Hl7Path.TryParse("PID.3.1", out Hl7PathRef first));
        Assert.Equal("12345", Hl7Path.Get(msg, first));
        Assert.True(Hl7Path.TryParse("PID.3[2].1", out Hl7PathRef second));
        Assert.Equal("98765", Hl7Path.Get(msg, second));
        Assert.True(Hl7Path.TryParse("PID.3[9].1", out Hl7PathRef beyond));
        Assert.Null(Hl7Path.Get(msg, beyond));

        // Write: the untouched repetition survives.
        Assert.Equal(
            "NEW~98765^^^HOSP",
            Hl7Path.ComputeFieldValue("12345~98765^^^HOSP", first, "NEW", EncodingChars.Default));
        Assert.Equal(
            "12345~NEW^^^HOSP",
            Hl7Path.ComputeFieldValue("12345~98765^^^HOSP", second, "NEW", EncodingChars.Default));
    }

    /// <summary>
    /// A field-level write replaces one repetition, not the whole field.
    /// </summary>
    /// <remarks>
    /// A component-less write does not replace everything. The uniform rule — no index means the first
    /// repetition, at every level — is the one that states in a sentence and does not lose data.
    /// </remarks>
    [Fact]
    public void AFieldLevelWriteReplacesOnlyTheAddressedRepetition()
    {
        Assert.True(Hl7Path.TryParse("PID.3", out Hl7PathRef r));

        Assert.Equal("NEW~B", Hl7Path.ComputeFieldValue("A~B", r, "NEW", EncodingChars.Default));
    }

    /// <summary>
    /// Writing past the last repetition grows the field, as component writes already do.
    /// </summary>
    [Fact]
    public void WritingBeyondTheLastRepetitionGrowsTheField()
    {
        Assert.True(Hl7Path.TryParse("PID.3[3]", out Hl7PathRef r));

        Assert.Equal("A~B~NEW", Hl7Path.ComputeFieldValue("A~B", r, "NEW", EncodingChars.Default));
    }

    #endregion
}
