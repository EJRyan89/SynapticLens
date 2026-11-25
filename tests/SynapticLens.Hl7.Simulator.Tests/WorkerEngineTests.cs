using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using NSubstitute;
using SynapticLens.Core.Models;
using SynapticLens.Core.Net;
using SynapticLens.Core.Streaming;
using SynapticLens.Core.Timing;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Codecs;
using SynapticLens.Hl7.Worker;
using SynapticLens.TestSupport;

namespace SynapticLens.Hl7.Simulator.Tests;

/// <summary>
/// <see cref="WorkerEngine"/> — a stream run out of process, observed through the event lines it writes.
/// </summary>
/// <remarks>
/// Here rather than in a project of its own because the worker is the Simulator's out-of-process runner and has
/// no other consumer: a stream fast enough to cross the dispatch threshold is sent from it. The engine is run in
/// process over an in-memory transport and a substituted codec, as <c>StreamManager</c> is in the tests beside
/// this — what is under test is what the engine sends and what it reports, not the socket beneath it.
/// </remarks>
public class WorkerEngineTests
{
    #region Non-Public Data Members

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    // MSH-10 is a one-character placeholder, as the Simulator's schedule builder leaves it for a stream issuing
    // fresh control ids; the span below covers exactly that character.
    private const string Adt = "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A01|0|P|2.5\rPID|1||1\r";

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// A codec that acknowledges every message with an AA naming its MSH-10, recording each control id it is
    /// handed — which is to say, each one the worker put on the wire.
    /// </summary>
    private static IHl7Codec EchoingPeer(List<string> received)
    {
        Hl7Parser parser = new();
        IHl7Codec codec = Substitute.For<IHl7Codec>();
        codec.SendAsync(Arg.Any<ITransportChannel>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                string controlId = parser.Parse(Encoding.UTF8.GetString(call.Arg<byte[]>()).Trim('\r'))
                    .Field(Hl7Segments.Msh, 10);
                lock (received)
                {
                    received.Add(controlId);
                }

                string ack = $"MSH|^~\\&|R|RF|App|Fac|20240101120001||ACK^A01^ACK|A1|P|2.5\rMSA|AA|{controlId}\r";
                return Task.FromResult(new SendResult(AckCode.AA, Encoding.UTF8.GetBytes(ack)));
            });
        return codec;
    }

    /// <summary>
    /// Runs <paramref name="slot"/> twice against an echoing peer, returning the events the engine wrote and the
    /// control ids the peer received.
    /// </summary>
    /// <remarks>
    /// Control input is a pipe held open for the whole run: the engine reads end-of-input as "stop", so an empty
    /// reader would end the run before its first send.
    /// </remarks>
    private static async Task<(List<WorkerEvent> Events, List<string> Received)> RunTwiceAsync(SendSlot slot)
    {
        List<string> received = [];
        InMemoryTransport transport = InMemoryTransport.Dialler(Substitute.For<ITransportChannel>());
        WorkerStartCommand command = new(
            new SendSchedule([slot], 20, 20, 20, 0, []),
            new TransportOptions { Role = TransportRole.Client },
            LoopCount: 2,
            DateTimeOffset.UtcNow);

        using AnonymousPipeServerStream control = new(PipeDirection.Out);
        using StreamReader controlInput = new(new AnonymousPipeClientStream(PipeDirection.In, control.ClientSafePipeHandle));
        using StringWriter output = new();

        await new WorkerEngine(output, _ => transport, _ => EchoingPeer(received))
            .RunAsync(command, controlInput)
            .WaitAsync(TimeSpan.FromSeconds(30));

        List<WorkerEvent> events =
        [
            .. output.ToString()
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(line => JsonSerializer.Deserialize<WorkerEvent>(line, Web)!),
        ];
        return (events, received);
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// A worker writes a new identifier into every send of a spanned slot and reports each one on its
    /// <c>sent</c> event — the identifier the peer actually received.
    /// </summary>
    /// <remarks>
    /// The out-of-process half of fresh control ids. The host correlates a dispatched stream's acknowledgements
    /// against the identifier this event carries, so a worker that rewrote the bytes but reported nothing would
    /// have every send checked against the source's id — and only for streams fast enough to be dispatched.
    /// </remarks>
    [Fact]
    public async Task EverySendCarriesANewControlIdAndReportsIt()
    {
        PayloadSpan span = new(Adt.IndexOf("|0|", StringComparison.Ordinal) + 1, 1);

        (List<WorkerEvent> events, List<string> received) =
            await RunTwiceAsync(new SendSlot(0, 0, Encoding.UTF8.GetBytes(Adt), span));

        List<WorkerEvent> sent = [.. events.Where(e => e.Type == "sent")];
        Assert.Equal(2, sent.Count);
        Assert.Equal(received, sent.Select(e => e.SendIdentifier));
        Assert.Equal(2, received.Distinct().Count());
        Assert.All(sent, e => Assert.Equal("AA", e.Ack));
        Assert.Contains(events, e => e.Type == "complete");
    }

    /// <summary>
    /// A slot without a span is sent as frozen, and its <c>sent</c> event carries no identifier.
    /// </summary>
    [Fact]
    public async Task AVerbatimSlotIsSentUnchangedWithNoIdentifier()
    {
        (List<WorkerEvent> events, List<string> received) =
            await RunTwiceAsync(new SendSlot(0, 0, Encoding.UTF8.GetBytes(Adt)));

        Assert.Equal(["0", "0"], received);
        Assert.All(events.Where(e => e.Type == "sent"), e => Assert.Null(e.SendIdentifier));
    }

    #endregion
}
