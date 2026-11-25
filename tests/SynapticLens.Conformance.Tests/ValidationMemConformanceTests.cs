using SynapticLens.Conformance.Tests.Common;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Conformance.Tests;

/// <summary>
/// IHE PCD Medical Equipment Management: the [PCD-15] device-management and [PCD-16] location transactions.
/// </summary>
/// <remarks>
/// One class for both because they are one story: two transactions of the same programme, the same seven-segment
/// shape reporting on equipment rather than on a patient, and — as it turns out — the same single divergence in
/// their reference messages.
/// </remarks>
public class ValidationMemConformanceTests : ValidationConformanceBase
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    private static bool TypeAccepted(Hl7Standard target, string msgType)
    {
        string message =
            $"MSH|^~\\&|App|Fac|R|RF|20240101120000||{msgType}|MSG1|P|2.6|||AL|NE||ASCII|||"
            + "IHE_PCD_015^IHE PCD^1.3.6.1.4.1.19376.1.6.1.15.1^ISO\rOBR|1";

        return !ValidateAs(target, message).Any(r => r.RuleName == "MSH-FieldValue" && r.FieldIndex == 9);
    }

    #endregion

    #region Public Interface

    /// <summary>
    /// Each equipment-management target with its own reference message, and the misspelling that message carries.
    /// </summary>
    public static TheoryData<Hl7Standard, string, string, string> ReferenceMessages()
        => new()
        {
            { Memdmc, NistReferenceDeviceManagement, "MDC_ATTR_POWER_STAT", "MDC_ ATTR_POWER_STAT" },
            { Memls, NistReferenceLocationServices, "MDC_EVT_LS_DEVICE", "MDC_EVT_LS_ DEVICE " },
        };

    #endregion

    #region Test Methods

    /// <summary>
    /// Each publisher reference message diverges on one thing only: a term id with a space typed into it.
    /// </summary>
    /// <remarks>
    /// The clearest reference-message divergence yet, and the only one that is unambiguously the artefact's
    /// mistake rather than a question about our rules. The code numbers are right and resolve to real terms;
    /// the spellings beside them carry a stray space, so the nomenclature and the message disagree about what
    /// term 67925 and term 203776 are called. That is precisely the authoring error <c>MDC-CodeNameMismatch</c>
    /// exists to catch, and the two messages catching it is evidence the rule works rather than a reason to
    /// soften it — contrast IDCO's sub-ids, where what the framework requires is itself the open question.
    /// <para>
    /// Everything else in both profiles passes: the structure, the field usage of the seven segments each
    /// references, the value set bindings, and the MSH constraints.
    /// </para>
    /// </remarks>
    [Theory]
    [MemberData(nameof(ReferenceMessages))]
    [Requirement(ConformanceRequirements.ValidationMemProfilesAreApplied)]
    public void EachReferenceMessageDivergesOnlyOnAMisspelledTermId(
        Hl7Standard target, string message, string nomenclatureSpelling, string messageSpelling)
    {
        ValidationResult finding = Assert.Single(ValidateAs(target, message));

        Assert.Equal("MDC-CodeNameMismatch", finding.RuleName);
        Assert.Contains(nomenclatureSpelling, finding.Detail, StringComparison.Ordinal);
        Assert.Contains(messageSpelling, finding.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// Each profile admits its own transaction and no other — including its sibling's.
    /// </summary>
    /// <remarks>
    /// The sibling cases are the ones worth having. <c>ORU^R44</c> and <c>ORU^R45</c> differ only in the trigger
    /// event, so a pin written against the message code alone would accept both, and these two profiles are the
    /// closest pair in the catalogue to get that wrong between.
    /// </remarks>
    [Theory]
    [InlineData("ORU^R44^ORU_R44", true, false)] // [PCD-15] device management
    [InlineData("ORU^R45^ORU_R45", false, true)] // [PCD-16] location services
    [InlineData("ORU^R01^ORU_R01", false, false)] // DEC's and IDCO's
    [InlineData("ADT^A01^ADT_A01", false, false)]
    [Requirement(ConformanceRequirements.ValidationMemMessageTypes)]
    public void EachProfileAcceptsItsOwnTransactionAndNotItsSiblings(
        string msgType, bool underMemdmc, bool underMemls)
    {
        Assert.Equal(underMemdmc, TypeAccepted(Memdmc, msgType));
        Assert.Equal(underMemls, TypeAccepted(Memls, msgType));
    }

    #endregion
}
