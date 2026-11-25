using System.Text;
using SynapticLens.Core.Models;
using SynapticLens.Core.Timing;
using SynapticLens.Hl7.Core;

namespace SynapticLens.Hl7.Simulator.Tests;

/// <summary>
/// <see cref="Hl7ScheduleBuilder"/> — turning a message set and replay options into a frozen send schedule.
/// </summary>
/// <remarks>
/// These were conformance tests until the suite's criteria were settled. Replay fidelity is not an external
/// mandate: no standard says a stream must reproduce its recorded gaps, scale them by a multiplier, or clamp an
/// outlier — that is this application's own promise about what "replay" means. It is a promise worth testing
/// hard, just not evidence of HL7 conformance. See <c>RequirementSource</c> for the rule.
/// </remarks>
public class Hl7ScheduleBuilderTests
{
    #region Non-Public Data Members

    private readonly Hl7Parser _parser = new();
    private readonly Hl7ScheduleBuilder _builder = new();

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// An ORU carrying <paramref name="ts"/> as its MSH-7, which drives timestamp-delta timing.
    /// </summary>
    private static string Oru(string ts)
        => $"MSH|^~\\&|D|F|R|RF|{ts}||ORU^R01|{ts}|P|2.5\rPID|1||X\rOBR|1\rOBX|1|NM|HR||1\r";

    private SendSchedule Build(string raw, ReplayOptions options)
        => _builder.Build(_parser.ParseFile(raw), options);

    /// <summary>
    /// The slot's payload as text, with <paramref name="marker"/> written over its identifier span.
    /// </summary>
    private static string WithIdentifier(SendSlot slot, string marker)
    {
        PayloadSpan span = Assert.NotNull(slot.IdentifierSpan);
        string text = Encoding.UTF8.GetString(slot.Payload);
        return text[..span.Offset] + marker + text[(span.Offset + span.Length)..];
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void TimestampDeltaModeReproducesTheGapsBetweenMessageTimestamps()
    {
        // Messages 2s then a further 3s apart.
        SendSchedule schedule = Build(
            Oru("20240101120000") + Oru("20240101120002") + Oru("20240101120005"),
            new ReplayOptions { Mode = TimingMode.TimestampDelta });

        Assert.Equal([0L, 2000L, 5000L], schedule.Slots.Select(s => s.OffsetMs));
    }

    [Fact]
    public void FixedRateModeSchedulesAtAUniformIntervalFromTheConfiguredRate()
    {
        SendSchedule schedule = Build(
            Oru("20240101120000") + Oru("20240101120002") + Oru("20240101120005"),
            new ReplayOptions { Mode = TimingMode.FixedRate, FixedRateHz = 2 }); // 2/sec -> 500ms apart

        Assert.Equal([0L, 500L, 1000L], schedule.Slots.Select(s => s.OffsetMs));
    }

    [Fact]
    public void ASpeedMultiplierScalesEveryIntervalProportionally()
    {
        SendSchedule schedule = Build(
            Oru("20240101120000") + Oru("20240101120004"), // 4s apart
            new ReplayOptions { Mode = TimingMode.TimestampDelta, SpeedMultiplier = 2 });

        Assert.Equal(2000, schedule.Slots[1].OffsetMs); // 4s at 2x
    }

    [Fact]
    public void AnIntervalBeyondTheGapCapIsClampedCountedAndWarned()
    {
        SendSchedule schedule = Build(
            Oru("20240101120000") + Oru("20240101120100"), // 60s gap
            new ReplayOptions { Mode = TimingMode.TimestampDelta, GapCapMs = 5000 });

        Assert.Equal(5000, schedule.Slots[1].OffsetMs); // clamped to the cap
        Assert.Equal(1, schedule.CappedGapCount); // and counted
        Assert.Contains(schedule.Warnings, w => w.Code == "Gap-Capped"); // and surfaced
    }

    [Fact]
    public void ASingleMessageStreamIsRejectedUnlessAFrequencyIsSupplied()
    {
        // No inter-message timing exists, so timestamp-delta cannot schedule it...
        SendSchedule rejected = Build(Oru("20240101120000"), new ReplayOptions { Mode = TimingMode.TimestampDelta });
        Assert.True(rejected.HasBlockingWarnings);
        Assert.Contains(
            rejected.Warnings, w => w.Code == "SingleMessage-Delta" && w.Severity == TimingSeverity.Error);

        // ...but a supplied rate makes it valid, repeating at that interval.
        SendSchedule accepted = Build(
            Oru("20240101120000"), new ReplayOptions { Mode = TimingMode.FixedRate, FixedRateHz = 2 });
        Assert.False(accepted.HasBlockingWarnings);
        Assert.Equal(500, accepted.WrapGapMs);
    }

    [Fact]
    public void FixedRateWithoutARateIsRejectedRatherThanDefaulted()
    {
        SendSchedule schedule = Build(
            Oru("20240101120000") + Oru("20240101120002"),
            new ReplayOptions { Mode = TimingMode.FixedRate }); // no FixedRateHz

        Assert.True(schedule.HasBlockingWarnings);
        Assert.Contains(
            schedule.Warnings, w => w.Code == "FixedRate-NoRate" && w.Severity == TimingSeverity.Error);
    }

    [Fact]
    public void AnUnknownWrapGapIsAdvisoryAndDoesNotBlockTheStream()
    {
        // The fixture carries no end timestamp, so the last message has no duration to derive a wrap gap from.
        SendSchedule schedule = Build(
            Oru("20240101120000") + Oru("20240101120002"),
            new ReplayOptions { Mode = TimingMode.TimestampDelta });

        Assert.Contains(
            schedule.Warnings, w => w.Code == "WrapGap-Unknown" && w.Severity == TimingSeverity.Warning);
        Assert.Equal(0, schedule.WrapGapMs);
        Assert.False(schedule.HasBlockingWarnings); // advisory — the stream can still run
    }

    /// <summary>
    /// With fresh control ids, each slot marks where its message's MSH-10 sits, and nothing else about the bytes
    /// changes.
    /// </summary>
    /// <remarks>
    /// The expectation is spelled out as the whole message with the id replaced by a marker, rather than as an
    /// offset: an offset agreeing with the code is only the code agreeing with itself, whereas the text shows the
    /// span lands on MSH-10 and on no other field. Two ids of different lengths, so each slot has to have
    /// found its own.
    /// </remarks>
    [Fact]
    public void FreshControlIdsMarkWhereEachMessagesMsh10SitsAndChangeNothingElse()
    {
        const string First = "MSH|^~\\&|D|F|R|RF|20240101120000||ORU^R01|A|P|2.5\rPID|1||X\r";
        const string Second = "MSH|^~\\&|D|F|R|RF|20240101120001||ORU^R01|LONGER-ID|P|2.5\rPID|1||Y\r";

        SendSchedule schedule = _builder.Build(
            _parser.ParseFile(First + Second),
            new ReplayOptions { Mode = TimingMode.FixedRate, FixedRateHz = 1 },
            freshControlIds: true);

        Assert.Equal(
            "MSH|^~\\&|D|F|R|RF|20240101120000||ORU^R01|<ID>|P|2.5\rPID|1||X\r",
            WithIdentifier(schedule.Slots[0], "<ID>"));
        Assert.Equal(
            "MSH|^~\\&|D|F|R|RF|20240101120001||ORU^R01|<ID>|P|2.5\rPID|1||Y\r",
            WithIdentifier(schedule.Slots[1], "<ID>"));
    }

    /// <summary>
    /// A message whose MSH stops before MSH-10 is given the field, so a fresh id still has somewhere to go.
    /// </summary>
    [Fact]
    public void FreshControlIdsSupplyAnMsh10TheSourceLacked()
    {
        SendSchedule schedule = _builder.Build(
            _parser.ParseFile("MSH|^~\\&|D|F|R|RF|20240101120000||ORU^R01\rPID|1||X\r"),
            new ReplayOptions { Mode = TimingMode.FixedRate, FixedRateHz = 1 },
            freshControlIds: true);

        Assert.Equal(
            "MSH|^~\\&|D|F|R|RF|20240101120000||ORU^R01|<ID>\rPID|1||X\r",
            WithIdentifier(Assert.Single(schedule.Slots), "<ID>"));
    }

    /// <summary>
    /// Without fresh control ids — the default — no slot carries a span, so replay sends the source's bytes.
    /// </summary>
    [Fact]
    public void ByDefaultNoSlotCarriesAnIdentifierSpan()
    {
        const string Raw = "MSH|^~\\&|D|F|R|RF|20240101120000||ORU^R01|A|P|2.5\rPID|1||X\r";

        SendSchedule schedule = Build(Raw, new ReplayOptions { Mode = TimingMode.FixedRate, FixedRateHz = 1 });

        SendSlot slot = Assert.Single(schedule.Slots);
        Assert.Null(slot.IdentifierSpan);
        Assert.Equal(Raw, Encoding.UTF8.GetString(slot.Payload));
    }

    #endregion
}
