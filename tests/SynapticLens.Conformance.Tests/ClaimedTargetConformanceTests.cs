using SynapticLens.Conformance.Tests.Common;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Conformance.Tests;

/// <summary>
/// The conformance target a message set claims in MSH-21 — what the Validator offers to check a set against.
/// </summary>
/// <remarks>
/// Read with the same test the validator uses to decide which profile governs a message, so a set is never
/// offered a target the validator would then judge it against differently. Every positive case is a publisher's
/// own reference message: the claim is the publisher's, not ours.
/// </remarks>
public class ClaimedTargetConformanceTests : ValidationConformanceBase
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    private Hl7Standard? ClaimedBy(params string[] raws)
        => ProfileClaims.ClaimedTarget([.. raws.Select(Parse)]);

    private static string[] ProfileIds(Hl7Standard target)
        => [.. target.Profiles.Select(p => p.ProfileId)];

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// The IPEC reference message claims IPEC, over the version IPEC is defined over.
    /// </summary>
    /// <remarks>
    /// The case the claim exists for: under the default target this message reports errors that IPEC itself
    /// resolves, and its MSH-21 has said which profile it follows all along.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationTargetClaimedByMsh21)]
    public void TheInfusionReferenceMessageClaimsIpec()
    {
        Hl7Standard claimed = Assert.IsType<Hl7Standard>(ClaimedBy(NistReferenceInfusion));

        Assert.Equal(Hl7Version.V26, claimed.Version);
        Assert.Equal(["pcd-ipec"], ProfileIds(claimed));
    }

    /// <summary>
    /// Two transactions publishing the same message type are told apart by the identifier, not by type.
    /// </summary>
    /// <remarks>
    /// DEC and IDCO both define <c>ORU^R01^ORU_R01</c>. A detector keyed on message type would claim both for
    /// either message; the publisher's constraint claims exactly one.
    /// </remarks>
    [Theory]
    [Requirement(ConformanceRequirements.ValidationTargetClaimedByMsh21)]
    [InlineData(NistReferenceOru, "pcd-dec")]
    [InlineData(NistReferenceIdco, "pcd-idco")]
    public void AnObservationReportClaimsOnlyTheTransactionItIdentifies(string raw, string expected)
    {
        Hl7Standard claimed = Assert.IsType<Hl7Standard>(ClaimedBy(raw));

        Assert.Equal([expected], ProfileIds(claimed));
    }

    /// <summary>
    /// A set carrying several transactions claims each of them once, in a stable order.
    /// </summary>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationTargetClaimedByMsh21)]
    public void AMixedSetClaimsEveryTransactionItCarriesOnce()
    {
        Hl7Standard claimed = Assert.IsType<Hl7Standard>(
            ClaimedBy(NistReferenceOru, NistReferenceAlert, NistReferenceOru));

        Assert.Equal(Hl7Version.V26, claimed.Version);
        Assert.Equal(["pcd-acm", "pcd-dec"], ProfileIds(claimed));
    }

    /// <summary>
    /// A set with no identifier claims nothing, rather than having the default or a type-based guess read into it.
    /// </summary>
    /// <remarks>
    /// The ITI profiles publish no MSH-21 constraint at all, so an ITI message can never claim one — which is the
    /// honest answer, not a gap: nothing in the message says which ITI transaction it follows.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationTargetClaimedByMsh21)]
    public void ASetThatIdentifiesNoProfileClaimsNoTarget()
        => Assert.Null(ClaimedBy(CleanAdt, PcdLeverAdt));

    /// <summary>
    /// An identifier no catalogued profile admits is not a claim on any of them.
    /// </summary>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationTargetClaimedByMsh21)]
    public void AnIdentifierNoProfileAdmitsClaimsNoTarget()
    {
        string unknown = NistReferenceOru.Replace(
            "IHE_PCD_001^IHE PCD^1.3.6.1.4.1.19376.1.6.4.1^ISO", "LOCAL_01^LOCAL^9.9.9^ISO", StringComparison.Ordinal);
        Assert.NotEqual(NistReferenceOru, unknown); // the substitution must have happened for this to mean anything

        Assert.Null(ClaimedBy(unknown));
    }

    /// <summary>
    /// One message claiming a profile is enough; the unidentified rest do not cancel it.
    /// </summary>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationTargetClaimedByMsh21)]
    public void AnUnidentifiedMessageBesideAClaimingOneDoesNotCancelTheClaim()
    {
        Hl7Standard claimed = Assert.IsType<Hl7Standard>(ClaimedBy(CleanAdt, NistReferenceInfusion));

        Assert.Equal(["pcd-ipec"], ProfileIds(claimed));
    }

    #endregion
}
