using SynapticLens.Core.Models;

namespace SynapticLens.Core.Timing;

/// <summary>
/// A run of bytes within a payload: where it starts and how long it is. A zero length marks an insertion point.
/// </summary>
/// <param name="Offset">Index of the first byte.</param>
/// <param name="Length">Number of bytes covered; zero inserts at <paramref name="Offset"/>.</param>
public readonly record struct PayloadSpan(int Offset, int Length);

/// <summary>
/// One scheduled send: the source message index, its offset from cycle start, and ready-to-send bytes.
/// </summary>
/// <param name="SourceIndex">Index of the message in its source set.</param>
/// <param name="OffsetMs">When the slot fires, measured from the start of its cycle.</param>
/// <param name="Payload">The frozen bytes.</param>
/// <param name="IdentifierSpan">
/// Where in <paramref name="Payload"/> each send writes a new identifier of its own, or
/// null to send the payload verbatim. Core never learns what the span means to the protocol — the layer that
/// built the schedule says where it is, and the executor only writes there.
/// </param>
public sealed record SendSlot(int SourceIndex, long OffsetMs, byte[] Payload, PayloadSpan? IdentifierSpan = null);

/// <summary>
/// A frozen, fully-resolved timing plan, protocol- and HL7-agnostic. Built by Hl7.Simulator's schedule
/// builder; consumed by <see cref="ScheduleExecutor"/>. Offsets already have speed-multiplier and
/// gap-capping applied; <see cref="SendSlot.Payload"/> is final framed-ready bytes.
/// </summary>
public sealed record SendSchedule(
    IReadOnlyList<SendSlot> Slots,
    long CycleDurationMs,
    long WrapGapMs,
    long MaxRawGapMs,
    int CappedGapCount,
    IReadOnlyList<TimingWarning> Warnings)
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// Smallest interval between consecutive sends within a cycle (incl. the loop wrap gap). Drives worker dispatch.
    /// </summary>
    public long MinIntervalMs
    {
        get
        {
            if (Slots.Count <= 1)
            {
                return WrapGapMs > 0 ? WrapGapMs : long.MaxValue;
            }

            long min = long.MaxValue;
            for (int i = 1; i < Slots.Count; i++)
            {
                min = Math.Min(min, Slots[i].OffsetMs - Slots[i - 1].OffsetMs);
            }

            if (WrapGapMs > 0)
            {
                min = Math.Min(min, WrapGapMs);
            }

            return min;
        }
    }

    public bool HasBlockingWarnings
        => Warnings.Any(w => w.Severity == TimingSeverity.Error);

    #endregion
}
