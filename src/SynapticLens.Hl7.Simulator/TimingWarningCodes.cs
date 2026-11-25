namespace SynapticLens.Hl7.Simulator;

/// <summary>
/// Stable codes emitted as the <c>Code</c> of a <see cref="SynapticLens.Core.Models.TimingWarning"/> by
/// <see cref="Hl7ScheduleBuilder"/>. The values are a published contract the UI and downstream consumers key
/// off, so changing one is a breaking change; <c>PublishedTimingCodesTests</c> pins each value against a literal
/// and fails the build. (It named a <c>ContractConstantsTests</c> that does not exist — the pinning lived in the
/// conformance suite until these codes were recognised as our contract rather than an external mandate.)
/// </summary>
public static class TimingWarningCodes
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    public const string GapCapped = "Gap-Capped";
    public const string WrapGapUnknown = "WrapGap-Unknown";
    public const string FixedRateNoRate = "FixedRate-NoRate";
    public const string SingleMessageDelta = "SingleMessage-Delta";
    public const string SingleMessageNoFrequency = "SingleMessage-NoFrequency";

    #endregion
}
