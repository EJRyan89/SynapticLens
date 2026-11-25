using System.Text.RegularExpressions;
using SynapticLens.Conformance.Tests.Common;
using SynapticLens.Hl7.Core.Models;
using SynapticLens.Hl7.Generator;

namespace SynapticLens.Conformance.Tests;

/// <summary>
/// §8 — Generation: what a synthesized message must carry because a published transaction says so.
/// </summary>
/// <remarks>
/// Most of what the generator promises is this application's own design and is asserted in
/// <c>Hl7.Generator.Tests</c>. What is here is the part an IHE transaction states: a query names the query its
/// transaction defines, and carries its parameters in the form that transaction specifies. The expected values
/// are the Technical Framework's, written as literals rather than read back from the generator's own map.
/// </remarks>
public partial class GenerationConformanceTests
{
    #region Non-Public Data Members

    private readonly Hl7MessageGenerator _generator = new();

    // A QPD-3 parameter name: a PID or PD1 field path, as ITI TF-2 §3.21.4.1.2.3 allows.
    [GeneratedRegex(@"^@(PID|PD1)(\.\d+)+$")]
    private static partial Regex DemographicsFieldPath();

    #endregion

    #region Non-Public Properties/Methods

    private ParsedMessage Generate(string msgType, Hl7Version version)
        => Assert.Single(_generator.Generate(new GenerationSpec
        {
            MsgType = msgType,
            Standard = new Hl7Standard(version, []),
            PatientId = "PAT123",
            PatientFamilyName = "SMITH",
        }).Messages);

    /// <summary>
    /// One message of <paramref name="msgType"/> generated for a v2.6 target applying <paramref name="profileId"/>.
    /// </summary>
    private ParsedMessage GenerateFor(string msgType, string profileId)
        => Assert.Single(_generator.Generate(new GenerationSpec
        {
            MsgType = msgType,
            Standard = new Hl7Standard(Hl7Version.V26, [new AppliedProfile(profileId)]),
        }).Messages);

    #endregion

    #region Test Methods

    /// <summary>
    /// A generated PDQ query names its query, and states its search as parameter expressions.
    /// </summary>
    /// <remarks>
    /// QPD-1 is exactly <c>IHE PDQ Query</c> — the name in its first component and nothing in any other, which
    /// the transaction forbids. Each QPD-3 repetition is a field path over PID or PD1 and a value, and a search
    /// naming <c>@PID.3.1</c> must name <c>@PID.3.4</c> beside it.
    /// </remarks>
    [Theory]
    [InlineData(Hl7Version.V251)]
    [InlineData(Hl7Version.V26)]
    [Requirement(ConformanceRequirements.GenerationPdqQueryNamesItsQuery)]
    public void APdqQueryNamesItsQueryAndStatesItsSearchAsParameters(Hl7Version version)
    {
        ParsedMessage msg = Generate("QBP^Q22", version);
        string[] qpd = msg.Segment("QPD")!;

        Assert.Equal("IHE PDQ Query", qpd[1]);

        string[] parameters = qpd[3].Split(msg.Encoding.Repetition);
        Assert.NotEmpty(parameters);
        foreach (string parameter in parameters)
        {
            string[] parts = parameter.Split(msg.Encoding.Component);
            Assert.Equal(2, parts.Length);
            Assert.Matches(DemographicsFieldPath(), parts[0]);
            Assert.NotEmpty(parts[1]);
        }

        string[] paths = [.. parameters.Select(p => p.Split(msg.Encoding.Component)[0])];
        Assert.False(
            paths.Contains("@PID.3.1") && !paths.Any(p => p.StartsWith("@PID.3.4", StringComparison.Ordinal)),
            $"QPD-3 names @PID.3.1 without @PID.3.4: '{qpd[3]}'.");
    }

    /// <summary>
    /// A generated PIX query names its query, and qualifies the identifier it asks about.
    /// </summary>
    /// <remarks>
    /// QPD-1 is <c>IHE PIX Query</c>. QPD-3 carries a single patient identifier, its id in the first component and
    /// its assigning authority in the fourth — by namespace id, or by universal id and universal id type.
    /// </remarks>
    [Theory]
    [InlineData(Hl7Version.V251)]
    [InlineData(Hl7Version.V26)]
    [Requirement(ConformanceRequirements.GenerationPixQueryNamesItsQuery)]
    public void APixQueryNamesItsQueryAndQualifiesThePersonIdentifier(Hl7Version version)
    {
        ParsedMessage msg = Generate("QBP^Q23", version);
        string[] qpd = msg.Segment("QPD")!;

        Assert.Equal("IHE PIX Query", qpd[1]);
        Assert.DoesNotContain(msg.Encoding.Repetition, qpd[3]);

        string[] cx = qpd[3].Split(msg.Encoding.Component);
        Assert.Equal("PAT123", cx[0]);
        Assert.True(cx.Length >= 4 && cx[3].Length > 0, $"QPD-3.4 (assigning authority) is unvalued: '{qpd[3]}'.");

        string[] authority = cx[3].Split(msg.Encoding.Subcomponent);
        Assert.True(
            authority[0].Length > 0 || (authority.Length >= 3 && authority[1].Length > 0 && authority[2].Length > 0),
            $"QPD-3.4 names neither a namespace id nor a universal id and its type: '{cx[3]}'.");
    }

    /// <summary>
    /// Several instances of a segment in one generated message number themselves in their set id.
    /// </summary>
    /// <remarks>
    /// Asked of every kind of segment a set id is generated for — an observation under the base standard, and a
    /// next of kin at the position IHE PAM publishes for it — because the two are numbered by different routes: a
    /// template for the first, the set id derived from the profile for the second.
    /// </remarks>
    [Theory]
    [InlineData("ORU^R01", "OBX", null)]
    [InlineData("ADT^A01", "NK1", "iti-pam-encounter")]
    [Requirement(ConformanceRequirements.GenerationInstancesNumberedBySetId)]
    public void SeveralInstancesOfASegmentNumberThemselvesInTheirSetId(string msgType, string segment, string? profile)
    {
        ParsedMessage msg = Assert.Single(_generator.Generate(new GenerationSpec
        {
            MsgType = msgType,
            Standard = new Hl7Standard(Hl7Version.V251, profile is null ? [] : [new AppliedProfile(profile)]),
            OptionalSegments = profile is null ? [] : [segment],
            Instances = [new SegmentInstances(segment, 3)],
        }).Messages);

        Assert.Equal(["1", "2", "3"], msg.Segments[segment].Select(fields => fields[1]));
    }

    /// <summary>
    /// A generated device report carrying several observations gives each its own place in the containment tree.
    /// </summary>
    [Fact]
    [Requirement(ConformanceRequirements.GenerationObservationsDistinctSubIds)]
    public void SeveralObservationsInOneDeviceReportCarryDistinctSubIds()
    {
        ParsedMessage msg = Assert.Single(_generator.Generate(new GenerationSpec
        {
            MsgType = "ORU^R01",
            Standard = new Hl7Standard(Hl7Version.V26, [new AppliedProfile("pcd-dec")]),
            Instances = [new SegmentInstances("OBX", 4)],
        }).Messages);

        string[] subIds = [.. msg.Segments["OBX"].Select(fields => fields[4])];
        Assert.Equal(4, subIds.Length);
        Assert.Equal(subIds.Length, subIds.Distinct(StringComparer.Ordinal).Count());
        Assert.All(subIds, Assert.NotEmpty);
    }

    /// <summary>
    /// A generated infusion pump event is IPEC's [PCD-10] message, and acknowledges as that transaction does.
    /// </summary>
    [Fact]
    [Requirement(ConformanceRequirements.GenerationPumpEventIsItsTransaction)]
    public void AnInfusionPumpEventIsIpecsTransaction()
    {
        ParsedMessage msg = GenerateFor("ORU^R42", "pcd-ipec");

        Assert.Equal("ORU^R42^ORU_R01", msg.Field("MSH", 9));
        Assert.Equal("AL", msg.Field("MSH", 15));
        Assert.Equal("NE", msg.Field("MSH", 16));
    }

    /// <summary>
    /// A generated infusion order is PIV's [PCD-03] request, and asks the pump to acknowledge it.
    /// </summary>
    [Fact]
    [Requirement(ConformanceRequirements.GenerationInfusionOrderIsItsTransaction)]
    public void AnInfusionOrderIsPivsTransaction()
    {
        ParsedMessage msg = GenerateFor("RGV^O15", "pcd-piv");

        Assert.Equal("RGV^O15^RGV_O15", msg.Field("MSH", 9));
        Assert.Equal("AL", msg.Field("MSH", 15));
        Assert.Equal("AL", msg.Field("MSH", 16));
    }

    /// <summary>
    /// A generated IDCO result claims IDCO in MSH-21 — the one field telling it apart from DEC's result.
    /// </summary>
    [Fact]
    [Requirement(ConformanceRequirements.GenerationIdcResultNamesIdco)]
    public void AnIdcResultNamesIdcoInItsProfileIdentifier()
    {
        string[] identifier = GenerateFor("ORU^R01", "pcd-idco").Field("MSH", 21).Split('^');

        Assert.Contains(identifier[2], new[] { "1.3.6.1.4.1.19376.1.6.4.9", "1.3.6.1.4.1.19376.1.6.1.9.1" });
        Assert.Equal("ISO", identifier[3]);
    }

    #endregion
}
