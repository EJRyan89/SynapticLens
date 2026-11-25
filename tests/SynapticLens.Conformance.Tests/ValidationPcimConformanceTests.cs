using SynapticLens.Conformance.Tests.Common;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Conformance.Tests;

/// <summary>
/// IHE PCD Patient Care Device Infrastructure Management: [DEV-19] subscription and the two association reports.
/// </summary>
public class ValidationPcimConformanceTests : ValidationConformanceBase
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// The two subscription messages, which validate clean.
    /// </summary>
    public static TheoryData<string> SubscriptionMessages()
        => new(NistReferenceSubscribe, NistReferenceCancelSubscription);

    /// <summary>
    /// The two association reports, which share a message type and differ only in the profile they identify.
    /// </summary>
    public static TheoryData<string> AssociationReports()
        => new(NistReferenceAssociationToManager, NistReferenceAssociationToConsumer);

    #endregion

    #region Test Methods

    [Theory]
    [MemberData(nameof(SubscriptionMessages))]
    [Requirement(ConformanceRequirements.ValidationPcimProfilesAreApplied)]
    public void TheSubscriptionReferenceMessagesValidateClean(string message)
        => Assert.Empty(ValidateAs(Pcim, message));

    /// <summary>
    /// Both association reports diverge only where the nomenclature does not enumerate the event they carry.
    /// </summary>
    /// <remarks>
    /// <c>MDC_ATTR_EVT_COND</c> is enumerated by RTMMS with infusion-pump events only, and PCIM reports a
    /// patient-device association through the same attribute. A Warning rather than an Error, which is the
    /// existing existence/lifecycle line: the term exists, it is the *pairing* the nomenclature does not list.
    /// Recorded rather than accommodated, as every other reference-message divergence is.
    /// </remarks>
    [Theory]
    [MemberData(nameof(AssociationReports))]
    [Requirement(ConformanceRequirements.ValidationPcimProfilesAreApplied)]
    public void TheAssociationReportsDivergeOnlyOnAnUnenumeratedEvent(string message)
    {
        ValidationResult finding = Assert.Single(ValidateAs(Pcim, message));

        Assert.Equal(Severity.Warning, finding.Severity);
        Assert.Equal("MDC-ValueNotListedForMetric", finding.RuleName);
    }

    /// <summary>
    /// The load-bearing one: one profile id holds two conformance profiles for one message type.
    /// </summary>
    /// <remarks>
    /// This is what could not be expressed before PCIM. <c>IheMessageProfiles</c> keyed a resource on
    /// <c>(profileId, messageType)</c> and refused to load a second under one key, so embedding [DEV-51] and
    /// [DEV-52] — both <c>ORU^R01^ORU_R01</c> under <c>pcd-pcim</c> — was impossible rather than merely wrong.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationPcimAssociationProfilesCoexist)]
    public void BothAssociationProfilesAreEmbeddedUnderOneProfileId()
        => Assert.Equal(2, IheMessageProfiles.FindAll(IheProfileCatalogue.PcdPcim, "ORU^R01^ORU_R01").Count);

    /// <summary>
    /// And each reference message selects exactly one of them, by the identifier it carries in MSH-21.
    /// </summary>
    /// <remarks>
    /// Asserted as the <em>absence</em> of <c>Profile-Ambiguous</c>, which is the only observable there is:
    /// [DEV-51] and [DEV-52] constrain almost the same things — the same OBR and PRT constraints, the same OBX
    /// constraint ids under different definition ids — so no message produces a different verdict under one
    /// than the other. What the warning's absence does prove is that MSH-21 narrowed two candidates to one,
    /// which is the mechanism; the test below shows it firing when it cannot.
    /// </remarks>
    [Theory]
    [MemberData(nameof(AssociationReports))]
    [Requirement(ConformanceRequirements.ValidationPcimAssociationProfilesCoexist)]
    public void EachAssociationReportSelectsOneProfileByItsIdentifier(string message)
        => Assert.DoesNotContain(ValidateAs(Pcim, message), r => r.RuleName == "Profile-Ambiguous");

    /// <summary>
    /// An association report identifying no profile is answered, and told that it was not identified.
    /// </summary>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationPcimAssociationProfilesCoexist)]
    public void AnAssociationReportWithoutAnIdentifierSaysWhichProfileWasAssumed()
    {
        // The [DEV-51] reference message with MSH-21 removed; everything else about it is unchanged.
        string unidentified = NistReferenceAssociationToManager.Replace(
            "IHE_DEV_051^IHE PCD^1.3.6.1.4.1.19376.1.6.1.51.1^ISO", string.Empty, StringComparison.Ordinal);

        ValidationResult ambiguous = Assert.Single(
            ValidateAs(Pcim, unidentified), r => r.RuleName == "Profile-Ambiguous");

        Assert.Equal(Severity.Warning, ambiguous.Severity);
        Assert.Equal(21, ambiguous.FieldIndex);
        Assert.Contains("pcd-pcim", ambiguous.Detail, StringComparison.Ordinal);
    }

    #endregion
}
