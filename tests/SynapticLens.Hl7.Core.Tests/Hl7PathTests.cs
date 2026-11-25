using SynapticLens.Hl7.Core.Models;
using SynapticLens.Hl7.Core.Tests.Common;

namespace SynapticLens.Hl7.Core.Tests;

public class Hl7PathTests
{
    #region Non-Public Data Members

    private readonly Hl7Parser _parser = new();

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// A path with no index addresses the first repetition, and says so in the ref.
    /// </summary>
    [Fact]
    public void AnUnindexedPathMeansTheFirstRepetition()
    {
        Assert.True(Hl7Path.TryParse("PID.3.1", out Hl7PathRef r));
        Assert.Equal(1, r.Repetition);
    }

    [Fact]
    public void ParsesAnExplicitRepetitionIndex()
    {
        Assert.True(Hl7Path.TryParse("PID.3[2].1", out Hl7PathRef r));
        Assert.Equal(3, r.Field);
        Assert.Equal(2, r.Repetition);
        Assert.Equal(1, r.Component);
    }

    [Fact]
    public void ParsesFullPath()
    {
        Assert.True(Hl7Path.TryParse("PV1.3.1.2", out Hl7PathRef r));
        Assert.Equal("PV1", r.Segment);
        Assert.Equal(3, r.Field);
        Assert.Equal(1, r.Component);
        Assert.Equal(2, r.Subcomponent);
    }

    /// <summary>
    /// A bracket on the segment names which occurrence of it, and a bracket on the field still names the field's
    /// repetition — the two indexes are independent.
    /// </summary>
    [Fact]
    public void ParsesASegmentOccurrenceBesideAFieldRepetition()
    {
        Assert.True(Hl7Path.TryParse("PID[2].3[2].1", out Hl7PathRef r));
        Assert.Equal("PID", r.Segment);
        Assert.Equal(2, r.SegmentOccurrence);
        Assert.Equal(3, r.Field);
        Assert.Equal(2, r.Repetition);
        Assert.Equal(1, r.Component);
    }

    /// <summary>
    /// Every path written before segments could be indexed keeps meaning the first occurrence.
    /// </summary>
    [Theory]
    [InlineData("OBX.5")]
    [InlineData("PID.3[2].1")]
    [InlineData("pv1.3.1.2")]
    public void AnUnindexedSegmentMeansTheFirstOccurrence(string path)
    {
        Assert.True(Hl7Path.TryParse(path, out Hl7PathRef r));
        Assert.Equal(1, r.SegmentOccurrence);
    }

    [Theory]
    [InlineData("OBX[0].5")]     // occurrences are 1-based, like the validator's count
    [InlineData("OBX[-1].5")]
    [InlineData("OBX[].5")]
    [InlineData("OBX[x].5")]
    [InlineData("OBX[2.5")]      // unclosed
    [InlineData("[2].5")]        // no segment id
    [InlineData("OBX[2]x.5")]    // trailing text after the index
    public void RejectsMalformedSegmentOccurrences(string path)
        => Assert.False(Hl7Path.TryParse(path, out _));

    /// <summary>
    /// The nth occurrence resolves, counted in document order among segments sharing the id — the same count
    /// <c>ValidationResult.SegmentOccurrence</c> reports — and one past the last is absent rather than blank.
    /// </summary>
    [Fact]
    public void ResolvesTheNamedOccurrenceOfARepeatedSegment()
    {
        ParsedMessage msg = _parser.Parse(
            "MSH|^~\\&|A|F|R|RF|20240101120000||ORU^R01|M1|P|2.5\rPID|||1\rOBR|1\r" +
            "OBX|1|NM|HR||72\rOBX|2|NM|SPO2||97\rOBX|3|NM|RR||16");

        Assert.True(Hl7Path.TryParse("OBX.5", out Hl7PathRef first));
        Assert.True(Hl7Path.TryParse("OBX[2].5", out Hl7PathRef second));
        Assert.True(Hl7Path.TryParse("OBX[3].3", out Hl7PathRef third));
        Assert.True(Hl7Path.TryParse("OBX[4].5", out Hl7PathRef fourth));

        Assert.Equal("72", Hl7Path.Get(msg, first));
        Assert.Equal("97", Hl7Path.Get(msg, second));
        Assert.Equal("RR", Hl7Path.Get(msg, third));
        Assert.Null(Hl7Path.Get(msg, fourth));
    }

    [Theory]
    [InlineData("")]
    [InlineData("PV1")]
    [InlineData("PV1.0")]
    [InlineData("PV1.x")]
    [InlineData("PV1.3[0]")]     // repetitions are 1-based
    [InlineData("PV1.3[-1]")]
    [InlineData("PV1.3[x]")]
    [InlineData("PV1.3[2")]      // unclosed
    [InlineData("PV1.3]")]
    public void RejectsInvalidPaths(string path)
        => Assert.False(Hl7Path.TryParse(path, out _));

    [Fact]
    public void ResolvesFieldAndComponent()
    {
        ParsedMessage msg = _parser.Parse(Fixtures.ValidAdt.Trim('\r'));
        Assert.True(Hl7Path.TryParse("PV1.3", out Hl7PathRef field));
        Assert.Equal("WARD^101^A", Hl7Path.Get(msg, field));
        Assert.True(Hl7Path.TryParse("PV1.3.2", out Hl7PathRef componentPath));
        Assert.Equal("101", Hl7Path.Get(msg, componentPath));
    }

    [Fact]
    public void ComputeFieldValueSetsComponentLevel()
    {
        Assert.True(Hl7Path.TryParse("PV1.3.1", out Hl7PathRef r));
        string updated = Hl7Path.ComputeFieldValue("WARD^101^A", r, "ICU", EncodingChars.Default);
        Assert.Equal("ICU^101^A", updated);
    }

    #endregion
}
