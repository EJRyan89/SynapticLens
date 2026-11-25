using NSubstitute;
using SynapticLens.Core.Models;
using SynapticLens.Core.Refusals;
using SynapticLens.Core.Streaming;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;
using SynapticLens.Hl7.Simulator.Models;

namespace SynapticLens.Hl7.Simulator.Tests;

/// <summary>
/// Repointing an existing stream at a different source.
/// </summary>
/// <remarks>
/// Not a swap of an id: a stream holds the <em>substituted</em> messages and a schedule precomputed from them,
/// so changing the source has to re-run substitutions and rebuild the schedule or the stream would replay the
/// old set under a new label.
/// <para>
/// The refusal while live is the part worth the most care. <c>ReviewAck</c> correlates each acknowledgement
/// against <c>Messages[SourceIndex]</c>, so exchanging the message set under a running schedule would check
/// acknowledgements against the wrong messages — reporting conformance failures that are artefacts of the edit,
/// with nothing crashing to say so.
/// </para>
/// </remarks>
public class StreamSourceChangeTests
{
    #region Non-Public Data Members

    private readonly Hl7Parser _parser = new();

    // One message, and MSH-7 fixed so the two sources differ in count rather than in timing.
    private const string OneAdt =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A01|M1|P|2.5\rEVN|A01|20240101120000\rPID|1||1\rPV1|1|I|WARD\r";

    private const string TwoAdt =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A01|M1|P|2.5\rEVN|A01|20240101120000\rPID|1||1\rPV1|1|I|WARD\r"
        + "MSH|^~\\&|App|Fac|R|RF|20240101120100||ADT^A01|M2|P|2.5\rEVN|A01|20240101120100\rPID|1||2\rPV1|1|I|WARD\r";

    #endregion

    #region Non-Public Properties/Methods

    private (StreamManager Manager, string OneMessage, string TwoMessages) Seed()
    {
        StreamManager manager = new();
        StreamTemplate one = manager.RegisterTemplate("one.hl7", _parser.ParseFile(OneAdt), []);
        StreamTemplate two = manager.RegisterTemplate("two.hl7", _parser.ParseFile(TwoAdt), []);
        return (manager, one.TemplateId, two.TemplateId);
    }

    private static ReplayOptions FixedRate(int loops = 3)
        => new() { Mode = TimingMode.FixedRate, FixedRateHz = 10, LoopCount = loops };

    /// <summary>
    /// Puts an instance into a live state without a socket, by binding a stand-in runnable.
    /// </summary>
    private static async Task GoLiveAsync(StreamInstance inst)
        => await inst.StartAsync(Substitute.For<IStreamRunnable>(), DateTimeOffset.UtcNow);

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void RepointingReplacesTheMessagesTheStreamWillSend()
    {
        (StreamManager manager, string one, string two) = Seed();
        StreamInstance inst = manager.CreateInstance(Guid.NewGuid(), one, "s", []);

        manager.SetSource(inst.StreamId, two, []);

        Assert.Equal(two, inst.TemplateId);
        Assert.Equal(2, inst.Messages.Count);
    }

    /// <summary>
    /// The schedule is precomputed from the messages, so a stale one would replay the previous source.
    /// </summary>
    [Fact]
    public void RepointingRebuildsTheScheduleWithTheOptionsTheStreamAlreadyHad()
    {
        (StreamManager manager, string one, string two) = Seed();
        StreamInstance inst = manager.CreateInstance(Guid.NewGuid(), one, "s", []);
        manager.BuildSchedule(inst.StreamId, FixedRate(loops: 3));
        Assert.Single(inst.Schedule!.Slots);

        manager.SetSource(inst.StreamId, two, []);

        // One slot per message of the *new* source...
        Assert.Equal(2, inst.Schedule!.Slots.Count);
        // ...and the stream keeps the loop count it was scheduled with, rather than silently resetting it.
        Assert.Equal(3, inst.LoopCount);
        Assert.Equal(StreamStatus.Scheduled, inst.Status);
    }

    /// <summary>
    /// A stream issuing fresh control ids keeps issuing them after its source changes.
    /// </summary>
    /// <remarks>
    /// Repointing rebuilds the schedule on a path of its own, so a setting honoured only where the stream was
    /// first scheduled would be dropped here without a sound — and the stream would go back to resending one id.
    /// </remarks>
    [Fact]
    public void RepointingKeepsFreshControlIds()
    {
        (StreamManager manager, string one, string two) = Seed();
        StreamInstance inst = manager.CreateInstance(Guid.NewGuid(), one, "s", [], freshControlIds: true);
        manager.BuildSchedule(inst.StreamId, FixedRate());

        manager.SetSource(inst.StreamId, two, []);

        Assert.All(inst.Schedule!.Slots, s => Assert.NotNull(s.IdentifierSpan));
    }

    [Fact]
    public void RepointingReAppliesTheSubstitutionsItIsGiven()
    {
        (StreamManager manager, string one, string two) = Seed();
        StreamInstance inst = manager.CreateInstance(
            Guid.NewGuid(), one, "s", [new FieldSubstitution("PV1.3", "ROOM_A")]);

        manager.SetSource(inst.StreamId, two, [new FieldSubstitution("PV1.3", "ROOM_B")]);

        Assert.All(inst.Messages, m => Assert.Equal("ROOM_B", m.Segment(Hl7Segments.Pv1)![3]));
    }

    /// <summary>
    /// A stream with no schedule yet stays unscheduled — there are no options to rebuild from.
    /// </summary>
    [Fact]
    public void RepointingAnUnscheduledStreamLeavesItUnscheduled()
    {
        (StreamManager manager, string one, string two) = Seed();
        StreamInstance inst = manager.CreateInstance(Guid.NewGuid(), one, "s", []);

        manager.SetSource(inst.StreamId, two, []);

        Assert.Null(inst.Schedule);
        Assert.Equal(StreamStatus.Idle, inst.Status);
    }

    [Theory]
    [InlineData(StreamStatus.Running)]
    [InlineData(StreamStatus.Paused)]
    [InlineData(StreamStatus.Listening)]
    public async Task RepointingALiveStreamIsRefused(StreamStatus live)
    {
        (StreamManager manager, string one, string two) = Seed();
        StreamInstance inst = manager.CreateInstance(Guid.NewGuid(), one, "s", []);
        manager.BuildSchedule(inst.StreamId, FixedRate());

        switch (live)
        {
            case StreamStatus.Listening:
                inst.MarkListening();
                break;
            case StreamStatus.Paused:
                await GoLiveAsync(inst);
                inst.Pause();
                break;
            default:
                await GoLiveAsync(inst);
                break;
        }

        Assert.Equal(live, inst.Status);
        InvalidStateRefusal ex = Assert.Throws<InvalidStateRefusal>(() => manager.SetSource(inst.StreamId, two, []));
        Assert.Equal("StreamNotStopped", ex.Kind);
        // One kind for all three live states, with the state that blocked it as a parameter — so a renderer
        // writes one sentence naming the state, rather than three kinds it has to keep in step with this enum.
        Assert.Equal(live.ToString(), ex.Parameters["status"]);
        // And the refusal left the stream alone rather than half-changing it.
        Assert.Equal(one, inst.TemplateId);
        Assert.Single(inst.Messages);
    }

    [Fact]
    public void RepointingAtAnUnknownTemplateIsRefused()
    {
        (StreamManager manager, string one, _) = Seed();
        StreamInstance inst = manager.CreateInstance(Guid.NewGuid(), one, "s", []);

        Assert.Throws<NotFoundRefusal>(() => manager.SetSource(inst.StreamId, "no-such-template", []));
        Assert.Equal(one, inst.TemplateId);
    }

    #endregion
}
