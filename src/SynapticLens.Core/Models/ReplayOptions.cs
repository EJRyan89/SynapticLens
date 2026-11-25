namespace SynapticLens.Core.Models;

/// <summary>
/// How inter-message timing is derived when building a send schedule.
/// </summary>
public enum TimingMode
{
    /// <summary>
    /// Use original message timestamps (MSH-7 deltas). Preserves periodic and aperiodic cadence.
    /// </summary>
    TimestampDelta,

    /// <summary>
    /// Uniform interval from a fixed rate; original timing discarded.
    /// </summary>
    FixedRate
}

/// <summary>
/// Timing-only replay configuration. Carries no transport or HL7 concerns.
/// </summary>
public sealed record ReplayOptions
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    public TimingMode Mode { get; init; } = TimingMode.TimestampDelta;

    /// <summary>
    /// 1.0 = real time. Applied to all offsets after gap-capping.
    /// </summary>
    public double SpeedMultiplier { get; init; } = 1.0;

    /// <summary>
    /// Messages/second. Required for FixedRate mode and for single-message templates.
    /// </summary>
    public double? FixedRateHz { get; init; }

    /// <summary>
    /// 0 = infinite.
    /// </summary>
    public int LoopCount { get; init; }

    /// <summary>
    /// Clamp any single inter-message gap to this many ms. Null = no cap.
    /// </summary>
    public long? GapCapMs { get; init; }

    #endregion
}
