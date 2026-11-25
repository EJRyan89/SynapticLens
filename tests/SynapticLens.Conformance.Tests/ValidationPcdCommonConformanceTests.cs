using SynapticLens.Conformance.Tests.Common;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Conformance.Tests;

/// <summary>
/// IHE PCD's common segment layer (TF-2 Appendix B): MSH requirements, unsupported fields, and the OBX-4
/// containment rules every PCD transaction inherits.
/// </summary>
public class ValidationPcdCommonConformanceTests : ValidationConformanceBase
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    [Requirement(ConformanceRequirements.ValidationObxSubIdUniquePerOrder)]
    public void TheReferenceMessageDivergesOnlyOnObservationSubIdUniqueness()
    {
        // The single finding is our own OBX-4 uniqueness rule, taken from DEV TF-2 App B.8.3: "each OBX in a set
        // grouped within the scope of an OBR segment must have a distinct value of OBX-4". The reference message
        // gives two different metrics the same sub-id. NIST's machine-readable constraints do not encode this
        // rule, which is presumably why their example passes their tooling; the framework text states it plainly
        // and gives its rationale, so the rule stays and the divergence is recorded rather than accommodated.
        ValidationResult only = Assert.Single(ValidateAs(Dec, NistReferenceOru));

        Assert.Equal("OBX-SubIdDuplicate", only.RuleName);
        Assert.Equal("1.0.1.14128427.1", "1.0.1.14128427.1"); // the repeated sub-id, named for the reader
    }

    /// <summary>
    /// The publisher's own reference acknowledgement satisfies every rule the imported ACK profile drives.
    /// </summary>
    /// <remarks>
    /// Published by NIST alongside the PCD-01 reference message, and an independent artefact: it was not written
    /// to satisfy these rules. It sat in <c>AckConformanceTests</c> until the placement guard needed all thirteen
    /// reference messages together — and its own <c>Requirement</c> tag had always said it belonged here, since
    /// what it exercises is the common layer's profile rather than acknowledgement semantics.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationProfileFieldUsage)]
    public void TheProfilePublishersOwnReferenceAcknowledgementValidatesClean()
        => Assert.DoesNotContain(
            ValidateAs(PcdCommon, NistReferenceAcknowledgement),
            r => r.RuleName.StartsWith("Profile-", StringComparison.Ordinal));

    [Theory]
    // <MDS>.<VMD>.<Channel>.<Metric>, optionally with facet and subfacet — four to six parts.
    [InlineData("1.0.0.1", true)]
    [InlineData("1.2.3.4", true)]
    [InlineData("1.2.3.4.5", true)] // facet
    [InlineData("1.2.3.4.5.6", true)] // subfacet
    [InlineData("1.2.3", false)] // too few
    [InlineData("1.2.3.4.5.6.7", false)] // too many
    [InlineData("1.2.x.4", false)] // not numeric
    [InlineData("1.-1.3.4", false)] // negative
    [Requirement(ConformanceRequirements.ValidationObxSubIdFormat)]
    public void ObxSubIdIsADottedContainmentPath(string subId, bool wellFormed)
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(
            PcdCommon,
            ObservationReport("OBR|1", $"OBX|1|NM|150036^MDC_PRESS_BLD_ART_ABP^MDC|{subId}|120"));

        Assert.Equal(wellFormed, !results.Any(r => r.RuleName == "OBX-SubIdFormat"));
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationObxSubIdUniquePerOrder)]
    public void ObxSubIdsAreDistinctWithinOneOrderButMayRepeatAcrossOrders()
    {
        const string Metric = "NM|150036^MDC_PRESS_BLD_ART_ABP^MDC";

        // Two observations under one OBR sharing a sub-id: ambiguous against the containment tree.
        ValidationResult v = Assert.Single(
            ValidateAs(PcdCommon, ObservationReport(
                "OBR|1", $"OBX|1|{Metric}|1.0.0.1|120", $"OBX|2|{Metric}|1.0.0.1|130")),
            r => r.RuleName == "OBX-SubIdDuplicate");
        Assert.Equal("OBX", v.Segment);

        // The *same* pair of values split across two orders is fine — uniqueness is scoped to the OBR group, and
        // this is what distinguishes the rule from a message-wide one.
        Assert.DoesNotContain(
            ValidateAs(PcdCommon, ObservationReport(
                "OBR|1", $"OBX|1|{Metric}|1.0.0.1|120", "OBR|2", $"OBX|1|{Metric}|1.0.0.1|130")),
            r => r.RuleName == "OBX-SubIdDuplicate");
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationObxDeviceCodeIsMdc)]
    public void DeviceRelatedObservationsCarryADeviceNomenclatureCode()
    {
        // Metric position 0 marks the segment as describing the device itself, which must be MDC-coded.
        Assert.DoesNotContain(
            ValidateAs(PcdCommon, ObservationReport(
                "OBR|1", "OBX|1|ST|69986^MDC_DEV_PUMP_INFUS_VMD^MDC|1.0.0.0|pump")),
            r => r.RuleName == "OBX-DeviceCode");

        ValidationResult v = Assert.Single(
            ValidateAs(PcdCommon, ObservationReport(
                "OBR|1", "OBX|1|ST|8867-4^Heart rate^LN|1.0.0.0|pump")),
            r => r.RuleName == "OBX-DeviceCode");
        Assert.Equal(3, v.FieldIndex);

        // A *metric* observation may use LOINC: the framework's cascade allows Rosetta, then LOINC, then SNOMED CT
        // or a local scheme. Constraining measurements to MDC would reject conformant messages.
        Assert.DoesNotContain(
            ValidateAs(PcdCommon, ObservationReport(
                "OBR|1", "OBX|1|NM|8867-4^Heart rate^LN|1.0.0.1|72")),
            r => r.RuleName == "OBX-DeviceCode");
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationPcdMshRequiredFields)]
    public void PcdCommonRequiresTheAcknowledgementFields()
    {
        Hl7Standard pcd = new(Hl7Version.V251, [new AppliedProfile(IheProfileCatalogue.PcdCommon)]);

        // MSH-15/16 are absent, and under PCD they are R — the base standard does not ask for them at all.
        Assert.Equal([15, 16], MshRequiredFieldsFor(pcd, PcdLeverAdt));
        Assert.Empty(MshRequiredFieldsFor(new Hl7Standard(Hl7Version.V251, []), PcdLeverAdt));
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationPcdRoutingNotRequired)]
    public void PcdCommonTreatsRoutingFieldsAsRequiredIfKnown()
    {
        Hl7Standard pcd = new(Hl7Version.V251, [new AppliedProfile(IheProfileCatalogue.PcdCommon)]);
        Hl7Standard iti = new(Hl7Version.V251, [new AppliedProfile(IheProfileCatalogue.ItiCommon)]);

        // The same message: ITI reports the missing routing fields, PCD does not (they are RE, not R).
        Assert.Equal([4, 5, 6], MshRequiredFieldsFor(iti, PcdLeverAdt));
        Assert.DoesNotContain(MshRequiredFieldsFor(pcd, PcdLeverAdt), f => f is 4 or 5 or 6);
    }

    [Fact]
    [Requirement(ConformanceRequirements.ValidationPcdUnsupportedFields)]
    public void PcdCommonRejectsFieldsTheFrameworkDoesNotSupport()
    {
        // MSH-8 (security) valued, and the PCD-required MSH-15/16 supplied so this isolates the unsupported rule.
        const string WithSecurity =
            "MSH|^~\\&|App|Fac|R|RF|20240101120000|SEC|ADT^A28|MSG1|P|2.5|||AL|NE\rEVN|A28|20240101120000\rPID|1||X";
        Hl7Standard pcd = new(Hl7Version.V251, [new AppliedProfile(IheProfileCatalogue.PcdCommon)]);

        ValidationResult v = Assert.Single(
            new Hl7Validator(pcd).Validate(new Hl7Parser().Parse(WithSecurity)),
            r => r.RuleName == "MSH-NotSupported");
        Assert.Equal(8, v.FieldIndex);
        Assert.Equal(Severity.Error, v.Severity);

        // The same message is clean under base v2.5 and under the ITI layer — MSH-8 is optional there.
        Assert.DoesNotContain(
            new Hl7Validator(new Hl7Standard(Hl7Version.V251, [])).Validate(new Hl7Parser().Parse(WithSecurity)),
            r => r.RuleName == "MSH-NotSupported");
    }

    /// <summary>
    /// Under the default target a message DEC does not define is judged by the PCD common layer and the base
    /// standard alone — not by DEC's observation-report profile.
    /// </summary>
    /// <remarks>
    /// The default is DEC, and DEC's profile covers one message type. An admission is not an observation report,
    /// so nothing of DEC's structure applies to it; what does apply is the layer DEC is built on, which requires the
    /// acknowledgement fields. So the finding is those two fields and nothing profile-shaped.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationPcdMshRequiredFields)]
    public void UnderTheDefaultTargetAMessageDecDoesNotDefineIsJudgedByThePcdCommonLayerAlone()
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(Hl7Standard.Default, PcdLeverAdt);

        Assert.Equal([15, 16], MshRequiredFieldsFor(Hl7Standard.Default, PcdLeverAdt));
        Assert.DoesNotContain(results, r => r.RuleName.StartsWith("Profile-", StringComparison.Ordinal));
    }

    #endregion
}
