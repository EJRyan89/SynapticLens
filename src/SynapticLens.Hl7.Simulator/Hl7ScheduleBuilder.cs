using System.Text;
using SynapticLens.Core.Models;
using SynapticLens.Core.Timing;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Simulator;

/// <summary>
/// Builds a Core <see cref="SendSchedule"/> from parsed messages + <see cref="ReplayOptions"/>.
/// </summary>
public class Hl7ScheduleBuilder
{
    #region Non-Public Data Members

    // MSH-10, the message control id. Named once, because the placeholder is written to it and the scan counts
    // to it. The placeholder's value never reaches the wire — every send overwrites it — but it must not be
    // empty: the parser drops a trailing empty field, so an empty MSH-10 on a message that ended there would
    // vanish again on the re-parse and leave the span nowhere to go.
    private const int ControlIdField = 10;
    private static readonly FieldSubstitution ControlIdPlaceholder = new($"{Hl7Segments.Msh}.{ControlIdField}", "0");

    private static readonly byte[] MshId = Encoding.ASCII.GetBytes(Hl7Segments.Msh);

    private readonly Hl7Encoder _encoder = new();
    private readonly FieldSubstitutor _substitutor = new();

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// Where MSH-10 sits in an encoded message, or null when the message does not begin with an MSH.
    /// </summary>
    /// <remarks>
    /// Read off the bytes rather than computed from the parsed fields, because the bytes are what the span
    /// indexes into. MSH-1 <em>is</em> the field separator, so MSH-<c>n</c> begins after the (<c>n</c> − 1)th
    /// separator counting that one. The separator is taken from the message itself, as the encoding-characters
    /// rule requires everywhere else; one outside ASCII cannot be found by a byte scan, so such a message is sent
    /// verbatim rather than rewritten somewhere wrong.
    /// </remarks>
    private PayloadSpan? ControlIdSpan(byte[] payload)
    {
        if (payload.Length <= MshId.Length || !payload.AsSpan(0, MshId.Length).SequenceEqual(MshId) || payload[MshId.Length] >= 0x80)
        {
            return null;
        }

        byte separator = payload[MshId.Length];
        byte terminator = (byte)_encoder.SegmentTerminator;
        int seen = 0;
        for (int i = MshId.Length; i < payload.Length && payload[i] != terminator; i++)
        {
            if (payload[i] != separator || ++seen < ControlIdField - 1)
            {
                continue;
            }

            int end = i + 1;
            while (end < payload.Length && payload[end] != separator && payload[end] != terminator)
            {
                end++;
            }

            return new PayloadSpan(i + 1, end - (i + 1));
        }

        return null;
    }

    /// <summary>
    /// Each message's bytes, and where each send writes its control id — none, when replay is verbatim.
    /// </summary>
    /// <remarks>
    /// MSH-10 is overwritten with a placeholder before encoding rather than located as the source held it, because
    /// the substitutor pads an MSH that stopped short of MSH-10 — so a message that never had a control id is
    /// given one instead of being sent without. It goes through <see cref="FieldSubstitutor"/> rather than a
    /// second field writer, for the reason that type gives.
    /// </remarks>
    private (byte[][] Payloads, PayloadSpan?[] Spans) Encode(IReadOnlyList<ParsedMessage> messages, bool freshControlIds)
    {
        if (!freshControlIds)
        {
            return ([.. messages.Select(_encoder.EncodeBytes)], new PayloadSpan?[messages.Count]);
        }

        (IReadOnlyList<ParsedMessage> placeheld, _) = _substitutor.Apply(messages, [ControlIdPlaceholder]);
        byte[][] payloads = [.. placeheld.Select(_encoder.EncodeBytes)];
        return (payloads, [.. payloads.Select(ControlIdSpan)]);
    }

    private static SendSchedule BuildSingle(byte[] payload, PayloadSpan? span, ReplayOptions options, double speed, List<TimingWarning> warnings)
    {
        if (options.Mode == TimingMode.TimestampDelta)
        {
            warnings.Add(new TimingWarning(TimingWarningCodes.SingleMessageDelta,
                "A single message has no inter-message timing; set a send frequency (Hz).", TimingSeverity.Error));
        }

        if (options.FixedRateHz is not > 0)
        {
            warnings.Add(new TimingWarning(TimingWarningCodes.SingleMessageNoFrequency,
                "A single-message stream requires a send frequency (FixedRateHz).", TimingSeverity.Error));
            return new SendSchedule([new SendSlot(0, 0, payload, span)], 0, 0, 0, 0, warnings);
        }

        long intervalMs = (long)Math.Round(1000.0 / options.FixedRateHz.Value / speed);
        return new SendSchedule([new SendSlot(0, 0, payload, span)], intervalMs, intervalMs, intervalMs, 0, warnings);
    }

    private static SendSchedule BuildFixedRate(
        byte[][] payloads, PayloadSpan?[] spans, ReplayOptions options, double speed, List<TimingWarning> warnings)
    {
        if (options.FixedRateHz is not > 0)
        {
            warnings.Add(new TimingWarning(TimingWarningCodes.FixedRateNoRate, "Fixed-rate mode requires FixedRateHz.", TimingSeverity.Error));
        }

        double hz = options.FixedRateHz is > 0 ? options.FixedRateHz.Value : 1.0;
        long intervalMs = (long)Math.Round(1000.0 / hz / speed);
        List<SendSlot> slots = [.. payloads.Select((p, i) => new SendSlot(i, i * intervalMs, p, spans[i]))];
        long cycle = slots.Count * intervalMs;
        return new SendSchedule(slots, cycle, intervalMs, intervalMs, 0, warnings);
    }

    private SendSchedule BuildTimestampDelta(
        IReadOnlyList<ParsedMessage> messages, byte[][] payloads, PayloadSpan?[] spans, ReplayOptions options, double speed,
        List<TimingWarning> warnings)
    {
        List<SendSlot> slots = new(messages.Count) { new(0, 0, payloads[0], spans[0]) };
        long rawCumulative = 0;
        long maxRawGap = 0;
        int cappedCount = 0;

        for (int i = 1; i < messages.Count; i++)
        {
            long rawGap = (long)(messages[i].StartTime - messages[i - 1].StartTime).TotalMilliseconds;
            if (rawGap < 0)
            {
                rawGap = 0;
            }

            maxRawGap = Math.Max(maxRawGap, rawGap);

            long gap = rawGap;
            if (options.GapCapMs is { } cap && gap > cap)
            {
                gap = cap;
                cappedCount++;
                warnings.Add(new TimingWarning(TimingWarningCodes.GapCapped,
                    $"Gap of {rawGap}ms between messages {i - 1} and {i} capped to {cap}ms."));
            }

            rawCumulative += gap;
            slots.Add(new SendSlot(i, (long)Math.Round(rawCumulative / speed), payloads[i], spans[i]));
        }

        // Loop wrap gap = last message's Duration (also subject to gap cap); flagged if unknown.
        long wrapRaw;
        TimeSpan? lastDuration = messages[^1].Duration;
        if (lastDuration is { } d)
        {
            wrapRaw = (long)d.TotalMilliseconds;
            if (options.GapCapMs is { } cap2 && wrapRaw > cap2)
            {
                wrapRaw = cap2;
            }
        }
        else
        {
            wrapRaw = 0;
            warnings.Add(new TimingWarning(TimingWarningCodes.WrapGapUnknown,
                "Last message has no end timestamp; loop wrap gap defaults to 0."));
        }

        long wrapGap = (long)Math.Round(wrapRaw / speed);
        long cycle = slots[^1].OffsetMs + wrapGap;
        return new SendSchedule(slots, cycle, wrapGap, maxRawGap, cappedCount, warnings);
    }

    #endregion

    #region Public Interface

    /// <summary>
    /// Freezes <paramref name="messages"/> into a schedule timed by <paramref name="options"/>.
    /// </summary>
    /// <param name="messages">The set to replay, substitutions already applied.</param>
    /// <param name="options">How the sends are timed.</param>
    /// <param name="freshControlIds">
    /// Whether every send carries a new MSH-10. Off, the default, sends each message's bytes verbatim on every
    /// send and every loop; on, each slot marks where MSH-10 sits and the executor writes a new identifier there
    /// per send. Only MSH-10 is touched — MSH-7 stays as recorded, because the timing above is read from it.
    /// A parameter here rather than a field of <see cref="ReplayOptions"/>, which is timing alone by contract.
    /// </param>
    public SendSchedule Build(IReadOnlyList<ParsedMessage> messages, ReplayOptions options, bool freshControlIds = false)
    {
        List<TimingWarning> warnings = [];
        (byte[][] payloads, PayloadSpan?[] spans) = Encode(messages, freshControlIds);
        double speed = options.SpeedMultiplier <= 0 ? 1.0 : options.SpeedMultiplier;

        if (messages.Count == 0)
        {
            return new SendSchedule([], 0, 0, 0, 0, warnings);
        }

        // Single-message template: timestamp-delta is undefined; require a send frequency.
        if (messages.Count == 1)
        {
            return BuildSingle(payloads[0], spans[0], options, speed, warnings);
        }

        return options.Mode == TimingMode.FixedRate
            ? BuildFixedRate(payloads, spans, options, speed, warnings)
            : BuildTimestampDelta(messages, payloads, spans, options, speed, warnings);
    }

    #endregion
}
