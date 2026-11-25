using NSubstitute;
using SynapticLens.Core.Models;
using SynapticLens.Core.Net;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Codecs;
using SynapticLens.Hl7.Core.Models;
using SynapticLens.Hl7.Simulator.Models;
using SynapticLens.TestSupport;

namespace SynapticLens.Hl7.Simulator.Tests;

/// <summary>
/// What the Simulator makes of the acknowledgement that comes back.
/// </summary>
/// <remarks>
/// Reading a returned ACK for its code answers "was it acknowledged". These pin the question a conformance
/// tester actually asks: was the acknowledgement itself well-formed, and was it acknowledging <em>this</em>
/// message. Driven through a real <c>StreamManager</c> rather than against a helper in isolation, because the
/// interesting failure is the response bytes never reaching the layer that understands them — a unit test of the
/// checking would pass happily while the plumbing dropped them.
/// </remarks>
public class AckReviewTests
{
    #region Non-Public Data Members

    // MSH-10 is "M1" — the id an acknowledgement has to echo in MSA-2 to be answering this message.
    private const string Adt =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A01^ADT_A01|M1|P|2.5\rEVN|A01|20240101120000\rPID|1||1\rPV1|1|I|WARD\r";

    private const string GoodAck = "MSH|^~\\&|R|RF|App|Fac|20240101120001||ACK^A01^ACK|A1|P|2.5\rMSA|AA|M1\r";

    // Structurally an acknowledgement, but answering something else entirely.
    private const string WrongMessageAck = "MSH|^~\\&|R|RF|App|Fac|20240101120001||ACK^A01^ACK|A1|P|2.5\rMSA|AA|SOMETHING-ELSE\r";

    // An MSH that says ACK with no MSA behind it: nothing reports an outcome, and nothing says what was answered.
    private const string AckWithNoMsa = "MSH|^~\\&|R|RF|App|Fac|20240101120001||ACK^A01^ACK|A1|P|2.5\r";

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// A codec that answers every send with <paramref name="response"/>, or with nothing when it is null.
    /// </summary>
    /// <remarks>
    /// Substituted because these tests are about what the Simulator does with a response, not about framing:
    /// a real codec over an in-memory channel has nothing on the far end to answer it.
    /// </remarks>
    private static IHl7Codec Answering(string? response)
    {
        SendResult result = response is null
            ? new SendResult(AckCode.NoAck, null)
            : new SendResult(AckCode.AA, System.Text.Encoding.UTF8.GetBytes(response));

        IHl7Codec codec = Substitute.For<IHl7Codec>();
        codec.SendAsync(Arg.Any<ITransportChannel>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(result));
        return codec;
    }

    /// <summary>
    /// Runs one message through a stream whose peer answers with <paramref name="response"/>, and returns what
    /// the Simulator reported about the acknowledgement.
    /// </summary>
    private static async Task<IReadOnlyList<ValidationResult>> FindingsFromAsync(string? response, bool validateAcks = true)
    {
        // A Client-role endpoint whose channel is never actually written to: the substituted codec answers
        // without touching it, so the channel only has to exist for the stream to have something to hold.
        InMemoryTransport transport = InMemoryTransport.Dialler(Substitute.For<ITransportChannel>());
        await using StreamManager manager = new(_ => transport, _ => Answering(response));

        StreamTemplate template = manager.RegisterTemplate("t", new Hl7Parser().ParseFile(Adt), []);
        StreamInstance inst = manager.CreateInstance(
            Guid.NewGuid(), template.TemplateId, "s", [], validateAcks, Targets.ItiCommonV26);
        // >= the 200ms worker threshold, so this stays in process: the worker's own relay is pinned separately,
        // in Core.Tests, and mixing the two would leave neither clearly covered.
        manager.BuildSchedule(inst.StreamId, new ReplayOptions { Mode = TimingMode.FixedRate, FixedRateHz = 1, LoopCount = 1 });
        manager.SetTransport(inst.StreamId, new TransportOptions { Protocol = Protocol.Tcp, Framing = Framing.Mllp });

        TaskCompletionSource<SentMessage> sent = new(TaskCreationOptions.RunContinuationsAsynchronously);
        manager.MessageSent += (_, m) => sent.TrySetResult(m);

        await manager.StartAsync(inst.StreamId).WaitAsync(TimeSpan.FromSeconds(10));

        SentMessage message = await sent.Task.WaitAsync(TimeSpan.FromSeconds(30));
        return message.AckFindings;
    }

    /// <summary>
    /// Replays <see cref="Adt"/> twice to a peer that acknowledges whatever MSH-10 it received, and returns the
    /// control ids that reached the peer beside what the Simulator reported for each send.
    /// </summary>
    private static async Task<(List<string> OnTheWire, List<SentMessage> Reported)> TwoLoopsAgainstAnEchoingPeerAsync(
        bool freshControlIds)
    {
        Hl7Parser parser = new();
        List<string> onTheWire = [];
        IHl7Codec codec = Substitute.For<IHl7Codec>();
        codec.SendAsync(Arg.Any<ITransportChannel>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                string controlId = parser.Parse(System.Text.Encoding.UTF8.GetString(call.Arg<byte[]>()).Trim('\r'))
                    .Field(Hl7Segments.Msh, 10);
                lock (onTheWire)
                {
                    onTheWire.Add(controlId);
                }

                string ack = $"MSH|^~\\&|R|RF|App|Fac|20240101120001||ACK^A01^ACK|A1|P|2.5\rMSA|AA|{controlId}\r";
                return Task.FromResult(new SendResult(AckCode.AA, System.Text.Encoding.UTF8.GetBytes(ack)));
            });

        InMemoryTransport transport = InMemoryTransport.Dialler(Substitute.For<ITransportChannel>());
        await using StreamManager manager = new(_ => transport, _ => codec);
        StreamTemplate template = manager.RegisterTemplate("t", parser.ParseFile(Adt), []);
        StreamInstance inst = manager.CreateInstance(
            Guid.NewGuid(), template.TemplateId, "s", [], validateAcks: true, Targets.ItiCommonV26, freshControlIds);
        // 5 Hz is a 200ms interval: the fastest rate that stays in process, which keeps two loops short.
        manager.BuildSchedule(inst.StreamId, new ReplayOptions { Mode = TimingMode.FixedRate, FixedRateHz = 5, LoopCount = 2 });
        manager.SetTransport(inst.StreamId, new TransportOptions { Protocol = Protocol.Tcp, Framing = Framing.Mllp });

        List<SentMessage> reported = [];
        TaskCompletionSource both = new(TaskCreationOptions.RunContinuationsAsynchronously);
        manager.MessageSent += (_, m) =>
        {
            lock (reported)
            {
                reported.Add(m);
                if (reported.Count == 2)
                {
                    both.TrySetResult();
                }
            }
        };

        await manager.StartAsync(inst.StreamId).WaitAsync(TimeSpan.FromSeconds(10));
        await both.Task.WaitAsync(TimeSpan.FromSeconds(30));
        return (onTheWire, reported);
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public async Task AConformingAcknowledgementRaisesNothing()
        => Assert.Empty(await FindingsFromAsync(GoodAck));

    /// <summary>
    /// An acknowledgement that names a different control id is reported.
    /// </summary>
    /// <remarks>
    /// The check that cannot live in <c>Hl7Validator</c>: its contract is one message in isolation, and this
    /// needs two — the acknowledgement, and the id of what was sent. The literal is the rule's published value
    /// written out here rather than the constant under test, so a rename of the contract fails loudly.
    /// </remarks>
    [Fact]
    public async Task AnAcknowledgementForADifferentMessageIsReported()
    {
        IReadOnlyList<ValidationResult> findings = await FindingsFromAsync(WrongMessageAck);

        ValidationResult finding = Assert.Single(findings);
        Assert.Equal("ACK-ControlIdMismatch", finding.RuleName);
        Assert.Equal(Severity.Error, finding.Severity);
        Assert.Contains("M1", finding.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// An acknowledgement with no MSA is reported as a missing required segment.
    /// </summary>
    /// <remarks>
    /// Structure, not correlation — which is why it comes from the validator and not from <c>AckInspector</c>.
    /// It reaches here at all because <c>Hl7MessageStructures</c> now carries a structure for ACK; without that
    /// entry the validator would apply only its generic MSH rules and pass this happily.
    /// </remarks>
    [Fact]
    public async Task AnAcknowledgementWithNoMsaIsReported()
    {
        IReadOnlyList<ValidationResult> findings = await FindingsFromAsync(AckWithNoMsa);

        Assert.Contains(findings, f => f.RuleName == "Required-Segment" && f.Segment == "MSA");
    }

    /// <summary>
    /// Bytes that are not an HL7 message at all are reported rather than passed over.
    /// </summary>
    /// <remarks>
    /// The quiet failure worth pinning: returning nothing when the response cannot be parsed would make garbage
    /// on the wire look identical to a clean acknowledgement. Reported through the validator's existing
    /// missing-MSH rule rather than a rule of its own, so there is one way to say "this is not a message".
    /// </remarks>
    [Fact]
    public async Task AResponseThatIsNotAMessageIsReported()
    {
        IReadOnlyList<ValidationResult> findings = await FindingsFromAsync("not an HL7 message at all");

        Assert.Contains(findings, f => f.RuleName == "MSH-Required");
    }

    /// <summary>
    /// Silence is left to the acknowledgement code, not reported as a finding.
    /// </summary>
    /// <remarks>
    /// Whether no answer is a defect depends on what MSH-15/16 asked for, which the sender chose; the feed
    /// already says <c>NoAck</c>. Raising a finding as well would fire on every deliberately unacknowledged
    /// stream — the fastest way to teach an operator to ignore the column.
    /// </remarks>
    [Fact]
    public async Task NoAcknowledgementAtAllIsNotAFinding()
        => Assert.Empty(await FindingsFromAsync(null));

    /// <summary>
    /// A stream created with checking off reports nothing, however wrong the acknowledgement is.
    /// </summary>
    /// <remarks>
    /// Uses the acknowledgement that <em>does</em> produce a finding when checking is on, so this cannot pass by
    /// accident on a clean response. The switch exists for cost: every message otherwise buys a parse and a
    /// validation pass, which is real at the rates the worker path exists to serve.
    /// </remarks>
    [Fact]
    public async Task CheckingCanBeSwitchedOffPerStream()
        => Assert.Empty(await FindingsFromAsync(WrongMessageAck, validateAcks: false));

    /// <summary>
    /// Two loops of one message, with fresh control ids: each send carries its own MSH-10, and the acknowledgement
    /// naming it is correlated clean.
    /// </summary>
    /// <remarks>
    /// Both halves in one run, because each alone is satisfiable by a broken build: distinct ids with correlation
    /// still reading the source's would report every send as a mismatch, and clean correlation over repeated ids
    /// is only the verbatim replay this switch exists to avoid. The ids are read from the bytes the peer received,
    /// so the assertion is about the wire rather than about what the stream says it sent.
    /// </remarks>
    [Fact]
    public async Task FreshControlIdsGiveEveryLoopItsOwnIdAndCorrelateClean()
    {
        (List<string> onTheWire, List<SentMessage> reported) = await TwoLoopsAgainstAnEchoingPeerAsync(freshControlIds: true);

        Assert.Equal(2, onTheWire.Distinct().Count());
        Assert.DoesNotContain("M1", onTheWire);
        Assert.Equal(onTheWire, reported.Select(m => m.Send.SendIdentifier));
        Assert.All(reported, m => Assert.Empty(m.AckFindings));
    }

    /// <summary>
    /// By default a loop resends the source's MSH-10 unchanged, and says it sent no identifier of its own.
    /// </summary>
    [Fact]
    public async Task ByDefaultEveryLoopResendsTheSourcesControlId()
    {
        (List<string> onTheWire, List<SentMessage> reported) = await TwoLoopsAgainstAnEchoingPeerAsync(freshControlIds: false);

        Assert.Equal(["M1", "M1"], onTheWire);
        Assert.All(reported, m => Assert.Null(m.Send.SendIdentifier));
        Assert.All(reported, m => Assert.Empty(m.AckFindings));
    }

    #endregion
}
