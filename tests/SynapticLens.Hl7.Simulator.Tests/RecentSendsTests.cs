using NSubstitute;
using SynapticLens.Core.Models;
using SynapticLens.Core.Net;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Codecs;
using SynapticLens.Hl7.Simulator.Models;
using SynapticLens.TestSupport;

namespace SynapticLens.Hl7.Simulator.Tests;

/// <summary>
/// The record a stream keeps of what it sent, which a feed that was not connected reads back.
/// </summary>
/// <remarks>
/// The live event is pushed once and not replayed, so a send made before the renderer's connection came up exists
/// for that feed only here. The receiver keeps the same record of what it received, pinned in
/// <c>RecentReceivedTests</c>.
/// </remarks>
public class RecentSendsTests
{
    #region Non-Public Data Members

    // MSH-10 is M1, MSH-7 2024-01-02 03:04:05; PID-3 repeats, so its first identifier is PAT100.
    private const string Adt =
        "MSH|^~\\&|App|Fac|R|RF|20240102030405||ADT^A01|M1|P|2.5\rEVN|A01|20240102030405\rPID|1||PAT100~PAT200^^^HOSP\rPV1|1|I|W\r";

    // A different message, to repoint the stream at once it has sent.
    private const string Other =
        "MSH|^~\\&|Elsewhere|Else|R|RF|20240101120000||ORU^R01|OTHER|P|2.5\rPID|1||9\rOBR|1\rOBX|1|NM|HR||72\r";

    #endregion

    #region Non-Public Properties/Methods

    private static IHl7Codec Acking()
    {
        IHl7Codec codec = Substitute.For<IHl7Codec>();
        codec.SendAsync(Arg.Any<ITransportChannel>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(new SendResult(AckCode.AA, null)));
        return codec;
    }

    /// <summary>
    /// Sends <see cref="Adt"/> once, and returns the stream with what the send's listener saw announced and recorded.
    /// </summary>
    private static async Task<(StreamManager Manager, StreamInstance Stream, SentMessage Announced, IReadOnlyList<SentMessage> Recorded)>
        SendOnceAsync()
    {
        StreamManager manager = new(_ => InMemoryTransport.Dialler(Substitute.For<ITransportChannel>()), _ => Acking());
        StreamTemplate template = manager.RegisterTemplate("t", new Hl7Parser().ParseFile(Adt), []);
        StreamInstance inst = manager.CreateInstance(Guid.NewGuid(), template.TemplateId, "s", []);
        // >= the 200ms worker threshold, so this stays in process.
        manager.BuildSchedule(inst.StreamId, new ReplayOptions { Mode = TimingMode.FixedRate, FixedRateHz = 1, LoopCount = 1 });
        manager.SetTransport(inst.StreamId, new TransportOptions { Protocol = Protocol.Tcp, Framing = Framing.Mllp });

        TaskCompletionSource<(SentMessage, IReadOnlyList<SentMessage>)> heard =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        manager.MessageSent += (stream, m) => heard.TrySetResult((m, stream.RecentSends.Snapshot()));

        await manager.StartAsync(inst.StreamId).WaitAsync(TimeSpan.FromSeconds(10));
        (SentMessage announced, IReadOnlyList<SentMessage> recorded) = await heard.Task.WaitAsync(TimeSpan.FromSeconds(30));
        return (manager, inst, announced, recorded);
    }

    #endregion

    #region Test Methods

    /// <summary>
    /// By the time a send is announced it is already in the record, so nothing a listener heard of is missing from
    /// what a late reader is given — the order the renderer's re-read relies on to leave no gap.
    /// </summary>
    [Fact]
    public async Task ASendIsRecordedBeforeItIsAnnounced()
    {
        (StreamManager manager, _, SentMessage announced, IReadOnlyList<SentMessage> recorded) = await SendOnceAsync();
        await using StreamManager owned = manager;

        Assert.Same(announced, Assert.Single(recorded));
    }

    /// <summary>
    /// A send says what its message was, the fields the Receiver's notification carries for the same columns.
    /// </summary>
    /// <remarks>
    /// The expectations are literals lifted from the fixture, not values re-read through the parser, so an
    /// extraction reading the wrong field position fails rather than agreeing with itself.
    /// </remarks>
    [Fact]
    public async Task ASendDescribesItsMessage()
    {
        (StreamManager manager, _, SentMessage sent, _) = await SendOnceAsync();
        await using StreamManager owned = manager;

        Assert.Equal("ADT^A01", sent.MsgType);
        Assert.Equal("M1", sent.ControlId);
        Assert.Equal("App|Fac", sent.Sender);
        Assert.Equal("R|RF", sent.Receiver);
        Assert.Equal("PAT100", sent.PatientId);
        Assert.Equal(new DateTimeOffset(2024, 1, 2, 3, 4, 5, TimeSpan.Zero), sent.MessageTime?.ToUniversalTime());
    }

    /// <summary>
    /// A stream repointed after it sent still describes its sends by the message that went out.
    /// </summary>
    /// <remarks>
    /// Why the description is taken at the moment of sending rather than looked up when the record is read: the
    /// source can change once the stream stops, and a lookup would then pin a message it never sent to the row.
    /// </remarks>
    [Fact]
    public async Task ARecordedSendOutlivesAChangeOfSource()
    {
        (StreamManager manager, StreamInstance stream, _, _) = await SendOnceAsync();
        await using StreamManager owned = manager;
        await manager.StopAsync(stream.StreamId);
        StreamTemplate other = manager.RegisterTemplate("o", new Hl7Parser().ParseFile(Other), []);

        manager.SetSource(stream.StreamId, other.TemplateId, []);

        Assert.Equal("M1", Assert.Single(stream.RecentSends.Snapshot()).ControlId);
    }

    #endregion
}
