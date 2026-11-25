using SynapticLens.Conformance.Tests.Common;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Conformance.Tests;

/// <summary>
/// IHE PCD Implantable Device Cardiac Observation: the [PCD-09] transaction and its published profile.
/// </summary>
public class ValidationIdcoConformanceTests : ValidationConformanceBase
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    public static TheoryData<Hl7Standard> TargetsIncludingIdco()
        => new(
            DecAndIdco,
            new Hl7Standard(Hl7Version.V26, [
                new AppliedProfile(IheProfileCatalogue.PcdIdco),
                new AppliedProfile(IheProfileCatalogue.PcdDec),
            ]));

    #endregion

    #region Test Methods

    /// <summary>
    /// The publisher's own reference message diverges only on the form of its observation sub-ids.
    /// </summary>
    /// <remarks>
    /// Everything the imported profile states passes — the structure, the field usage of its 21 segments, the
    /// value set bindings, the MSH constraints, and every <c>MDC_IDC_*</c> term the message uses. What is left
    /// is two IHE artefacts disagreeing, the third time a reference message has produced one.
    /// <para>
    /// DEV TF-2 App B.8.3 requires a valued OBX-4 to be a containment path of four to six integers, and this
    /// message writes <c>1</c> on the two battery observations. <b>Recorded rather than accommodated</b>, as
    /// PCD-01's duplicate sub-id and IPEC's four rejected terms are: weakening the rule to admit one example
    /// would stop it catching the authoring error it exists for.
    /// </para>
    /// <para>
    /// It may yet turn out to be a <em>scoping</em> question rather than a defect — App B.8.3's containment tree
    /// describes device MDS/VMD/channel/metric nesting, and an implanted device's interrogation session is not
    /// obviously that shape. Settling it needs the IDCO supplement, which this build does not have and does not
    /// store, so the divergence stands and this test is what will notice if the answer changes.
    /// </para>
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationIdcoProfileIsApplied)]
    public void TheReferenceMessageDivergesOnlyOnTheFormOfItsSubIds()
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(Idco, NistReferenceIdco);

        // Two observations, both carrying '1' — OBX-7 (battery status) and OBX-8 (battery voltage).
        Assert.Equal(2, results.Count);
        Assert.All(results, r => Assert.Equal("OBX-SubIdFormat", r.RuleName));
        Assert.All(results, r => Assert.Equal(4, r.FieldIndex));
    }

    /// <summary>
    /// The load-bearing one: DEC and IDCO publish the same MSH-9, and the message decides which governs it.
    /// </summary>
    /// <remarks>
    /// Both profiles define <c>ORU^R01^ORU_R01</c> and the picker can apply both at once, so without the profile
    /// identifier deciding, a PCD-09 message would be checked against whichever profile came first in the
    /// target — a plausible verdict computed against the wrong profile, and silent. The assertion is that adding
    /// DEC to the target changes nothing about how a PCD-09 message is judged, in either order.
    /// </remarks>
    [Theory]
    [MemberData(nameof(TargetsIncludingIdco))]
    [Requirement(ConformanceRequirements.ValidationProfileIdentifiedByMsh21)]
    public void ADecAndIdcoTargetJudgesAPcd09MessageAsIdco(Hl7Standard target)
    {
        IReadOnlyList<ValidationResult> alone = ValidateAs(Idco, NistReferenceIdco);
        IReadOnlyList<ValidationResult> together = ValidateAs(target, NistReferenceIdco);

        Assert.Equal(alone, together);
    }

    /// <summary>
    /// The profile admits its own transaction and no other.
    /// </summary>
    /// <remarks>
    /// Missing when IDCO first landed, and worth its own note. The imported profile pins MSH-9 through its own
    /// constraints, but those only run for a message the profile <em>matches</em> — so a message of the wrong
    /// type found no profile, ran none of its constraints, and went unreported. An MSH-9 pin read from the
    /// catalogue is what covers the case the imported profile structurally cannot.
    /// </remarks>
    [Theory]
    [InlineData("ORU^R01^ORU_R01", true)] // [PCD-09] Communicate IDC Observation
    [InlineData("ORU^R42^ORU_R01", false)] // IPEC's, sharing this one's structure id
    [InlineData("ORU^R40^ORU_R40", false)] // ACM's Report Alert
    [InlineData("ADT^A01^ADT_A01", false)]
    [Requirement(ConformanceRequirements.ValidationIdcoMessageType)]
    public void IdcoAcceptsItsOwnTransactionAndNothingElse(string msgType, bool accepted)
    {
        string message =
            $"MSH|^~\\&|App|Fac|R|RF|20240101120000||{msgType}|MSG1|P|2.6|||AL|NE||ASCII|||"
            + "IHE_PCD_009^IHE PCD^1.3.6.1.4.1.19376.1.6.1.9.1^ISO\rPID|1||X\rOBR|1";

        Assert.Equal(
            accepted,
            !ValidateAs(Idco, message).Any(r => r.RuleName == "MSH-FieldValue" && r.FieldIndex == 9));
    }

    #endregion
}
