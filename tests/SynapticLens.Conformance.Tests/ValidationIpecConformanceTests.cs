using SynapticLens.Conformance.Tests.Common;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Conformance.Tests;

/// <summary>
/// IHE PCD Infusion Pump Event Communication: the [PCD-10] transaction and its published profile.
/// </summary>
public class ValidationIpecConformanceTests : ValidationConformanceBase
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// The publisher's own reference message diverges only on four terms its own nomenclature rejects.
    /// </summary>
    /// <remarks>
    /// The strongest oracle available for a profile: IHE published both the conformance profile and this message,
    /// so the message owes nothing to the rules being tested. Everything the imported profile states — the
    /// structure, the field usage of 21 segments, the value set bindings, the MSH constraints — passes.
    /// <para>
    /// What is left is two IHE artefacts disagreeing with each other. RTMMS marks all four of these codes
    /// <c>Rejected</c>, and the PCD-10 reference message uses all four anyway. The divergence is recorded rather
    /// than accommodated, exactly as PCD-01's duplicate sub-id is: the nomenclature is the authority on whether a
    /// term exists, and weakening the rule to make one example pass would stop it catching the authoring error it
    /// exists for.
    /// </para>
    /// <para>
    /// A fifth finding was here until this message was first validated: the importer had welded RTMMS's
    /// <c>(Preferred)</c> annotation onto 28 reference ids, so <c>MDC_FLOW_FLUID_PUMP</c> — the spelling the
    /// nomenclature prefers — was reported as a mismatch. That was our defect and it was fixed, not recorded.
    /// Telling the two kinds apart is the whole work of adopting a reference message.
    /// </para>
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationMdcTermIsCurrent)]
    public void TheReferenceMessageDivergesOnlyOnTermsTheNomenclatureRejects()
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(Ipec, NistReferenceInfusion);

        // The statement worth pinning: the publisher's own message carries no Error under our rules. What is
        // left is advisory — four codes RTMMS no longer lists as current, which is a fact about the nomenclature
        // rather than a defect in the message.
        Assert.DoesNotContain(results, r => r.Severity == Severity.Error);
        Assert.All(results, r => Assert.Equal("MDC-TermStatus", r.RuleName));
        Assert.Equal(
            [
                "MDC_PUMP_ACTIVE_SOURCES",
                "MDC_PUMP_CURRENT_DELIVERY_STATUS",
                "MDC_PUMP_ENABLED_SOURCES",
                "MDC_PUMP_PROGRAM_DELIVERY_MODE",
            ],
            [.. results.Select(r => r.Detail.Split('\'')[3]).Order(StringComparer.Ordinal)]);
    }

    /// <summary>
    /// The profile admits its own transaction and no other.
    /// </summary>
    /// <remarks>
    /// The message-structure component is what makes this worth asserting rather than obvious: PCD-10 is
    /// <c>ORU^R42^ORU_R01</c>, so its trigger event and its structure id disagree — the structure is PCD-01's.
    /// A pin written against the structure alone would accept a DEC message, and one written against the code
    /// alone would accept both alert transactions.
    /// </remarks>
    [Theory]
    [InlineData("ORU^R42^ORU_R01", true)] // [PCD-10] Communicate Infusion Pump Event Data
    [InlineData("ORU^R01^ORU_R01", false)] // DEC's transaction, sharing this one's structure id
    [InlineData("ORU^R40^ORU_R40", false)] // ACM's Report Alert
    [InlineData("ADT^A01^ADT_A01", false)]
    [Requirement(ConformanceRequirements.ValidationIpecMessageType)]
    public void IpecAcceptsItsOwnTransactionAndNothingElse(string msgType, bool accepted)
    {
        string message =
            $"MSH|^~\\&|App|Fac|R|RF|20240101120000||{msgType}|MSG1|P|2.6|||AL|NE||ASCII|||"
            + "IHE_PCD_010^IHEPCD^1.3.6.1.4.1.19376.1.6.1.10.1^ISO\rPID|1||X\rOBR|1";

        Assert.Equal(
            accepted,
            !ValidateAs(Ipec, message).Any(r => r.RuleName == "MSH-FieldValue" && r.FieldIndex == 9));
    }

    /// <summary>
    /// The acknowledgement values are the published profile's, and a message of IPEC's own transaction is held to
    /// them.
    /// </summary>
    /// <remarks>
    /// DEV TF-2 Appendix B.1 names the transactions whose MSH-15 and MSH-16 it fixes, and [PCD-10] is not among
    /// them, so no framework text is restated by hand for IPEC. The profile's constraints are the only source,
    /// which makes this the test that fails if they stop being read: nothing else would report a pump event asking
    /// for the wrong acknowledgements.
    /// </remarks>
    [Fact]
    [Requirement(ConformanceRequirements.ValidationIpecAcknowledgementValues)]
    public void IpecHoldsItsOwnTransactionToTheAcknowledgementValuesItsProfilePublishes()
    {
        IReadOnlyList<ValidationResult> results = ValidateAs(
            Ipec, NistReferenceInfusion.Replace("|AL|NE|", "|NE|AL|", StringComparison.Ordinal));

        Assert.Equal(
            [15, 16],
            [
                .. results.Where(r => r.RuleName == "Profile-ConstraintViolated" && r.Segment == "MSH")
                    .Select(r => r.FieldIndex.GetValueOrDefault())
                    .Order(),
            ]);
        Assert.DoesNotContain(results, r => r.RuleName == "MSH-FieldValue");
    }

    #endregion
}
