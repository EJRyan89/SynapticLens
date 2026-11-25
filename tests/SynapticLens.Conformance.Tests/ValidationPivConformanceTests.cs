using SynapticLens.Conformance.Tests.Common;

namespace SynapticLens.Conformance.Tests;

/// <summary>
/// IHE PCD Point-of-care Infusion Verification: the [PCD-03] transaction and its two published profiles.
/// </summary>
public class ValidationPivConformanceTests : ValidationConformanceBase
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    public static TheoryData<string> ReferenceMessages()
        => new(NistReferenceInfusionOrder, NistReferenceInfusionOrderResponse);

    #endregion

    #region Test Methods

    /// <summary>
    /// Both of the publisher's reference messages validate clean — no divergence at all.
    /// </summary>
    /// <remarks>
    /// The first profile here whose reference artefacts pass without a recorded disagreement: DEC's duplicates a
    /// sub-id, IPEC's uses four terms its own nomenclature rejects, and IDCO's writes two sub-ids as plain
    /// integers. That this one is silent is worth asserting rather than assuming — it is the same oracle those
    /// three failed in their own ways, and a clean pass is evidence the imported profile is being applied, not
    /// evidence that nothing was checked. The message-type pin below is what separates those two readings.
    /// </remarks>
    [Theory]
    [MemberData(nameof(ReferenceMessages))]
    [Requirement(ConformanceRequirements.ValidationPivProfileIsApplied)]
    public void TheReferenceMessagesValidateClean(string message)
        => Assert.Empty(ValidateAs(Piv, message));

    /// <summary>
    /// The profile admits both directions of its own transaction and nothing else.
    /// </summary>
    /// <remarks>
    /// Worth pinning per direction because PIV is the first profile whose two messages carry <em>different</em>
    /// profile identifiers, so nothing about the request generalises to the response by construction.
    /// </remarks>
    [Theory]
    [InlineData("RGV^O15^RGV_O15", true)] // [PCD-03] the infusion order
    [InlineData("RRG^O16^RRG_O16", true)] // [PCD-03] its response
    [InlineData("ORU^R01^ORU_R01", false)] // DEC's and IDCO's transaction
    [InlineData("ORU^R42^ORU_R01", false)] // IPEC's
    [InlineData("ADT^A01^ADT_A01", false)]
    [Requirement(ConformanceRequirements.ValidationPivMessageTypes)]
    public void PivAcceptsBothDirectionsOfItsTransactionAndNothingElse(string msgType, bool accepted)
    {
        string message =
            $"MSH|^~\\&|App|Fac|R|RF|20240101120000||{msgType}|MSG1|P|2.6|||AL|NE||ASCII|||"
            + "IHE_PCD_O15^IHE PCD^1.3.6.1.4.1.19376.1.6.1.3.1^ISO\rMSA|AA|1";

        Assert.Equal(
            accepted,
            !ValidateAs(Piv, message).Any(r => r.RuleName == "MSH-FieldValue" && r.FieldIndex == 9));
    }

    #endregion
}
