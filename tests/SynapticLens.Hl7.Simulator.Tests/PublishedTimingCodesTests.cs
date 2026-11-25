namespace SynapticLens.Hl7.Simulator.Tests;

/// <summary>
/// The timing warning codes are values consumers key off, so their exact strings cannot change silently.
/// </summary>
/// <remarks>
/// A unit test rather than a conformance one, on the same footing as the validation rule ids: these strings are
/// ours. No standard names a "gap capped" warning, because no standard describes replaying a recording at all.
/// Contrast the acknowledgement codes, which HL7 Tables 0008 and 0155 mandate and which therefore stay in the
/// conformance suite — the difference is who is owed the promise.
/// <para>
/// Expectations are literals, never the constants: asserting a constant against itself pins nothing.
/// </para>
/// </remarks>
public class PublishedTimingCodesTests
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void TheTimingWarningCodesAreTheirPublishedValues()
    {
        Assert.Equal("Gap-Capped", TimingWarningCodes.GapCapped);
        Assert.Equal("WrapGap-Unknown", TimingWarningCodes.WrapGapUnknown);
        Assert.Equal("FixedRate-NoRate", TimingWarningCodes.FixedRateNoRate);
        Assert.Equal("SingleMessage-Delta", TimingWarningCodes.SingleMessageDelta);
        Assert.Equal("SingleMessage-NoFrequency", TimingWarningCodes.SingleMessageNoFrequency);
    }

    #endregion
}
