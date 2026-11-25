using System.Text;
using SynapticLens.Core.Models;
using SynapticLens.Core.Net;
using SynapticLens.Hl7.Core.Codecs;
using SynapticLens.Hl7.Core.Models;
using SynapticLens.Hl7.Receiver.Models;
using SynapticLens.TestSupport;

namespace SynapticLens.Hl7.Receiver.Tests;

/// <summary>
/// What the receiver reports about each message it takes in.
/// </summary>
/// <remarks>
/// The feed can only show what the notification carries, so these pin the extraction rather than the rendering.
/// Extracted here, on the inbound path, rather than in the renderer: the backend already owns parsing, and
/// parsing the same message twice is how the two answers drift apart.
/// </remarks>
public class ReceivedNotificationTests
{
    #region Non-Public Data Members

    // MSH-10 is MSGA1B2 and MSH-7 is 20240102030405 — both read back below as independent literals.
    private const string Oru =
        "MSH|^~\\&|App|Fac|R|RF|20240102030405||ORU^R01|MSGA1B2|P|2.5\rPID|1||X^^^MRN\rOBR|1\rOBX|1|NM|HR||72";

    // PID-3 repeats, and the first identifier carries no assigning authority — so a component-first read would
    // return "PAT100~PAT200" and call it a patient id.
    private const string WithRepeatingPatientId =
        "MSH|^~\\&|App|Fac|R|RF|20240102030405||ORU^R01|MSGREP|P|2.5\rPID|1||PAT100~PAT200^^^HOSP\rOBR|1";

    // No MSH-7 at all: the field is empty, which the parser resolves to the MinValue sentinel.
    private const string NoTimestampOru =
        "MSH|^~\\&|App|Fac|R|RF|||ORU^R01|MSGNOTS|P|2.5\rPID|1||X^^^MRN\rOBR|1\rOBX|1|NM|HR||72";

    // Valid except MSH-3..6, which the IHE common layer raises to required — so checked against it, this fails.
    private const string RoutinglessOru =
        "MSH|^~\\&|||||20240101120000||ORU^R01|MSGRL|P|2.5\rPID|1||X\rOBR|1\rOBX|1|NM|HR||72";

    // MSH-15 and MSH-16 both NE: the sender asks for no acknowledgement of any kind.
    private const string NoAckWantedOru =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01|MSGNE|P|2.5|||NE|NE\rPID|1||X^^^MRN\rOBR|1\rOBX|1|NM|HR||72";

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// Feeds <paramref name="message"/> to a listening receiver and returns what it reported.
    /// </summary>
    /// <param name="message">The message to send.</param>
    /// <param name="validate">
    /// Whether the receiver checks what it receives, against the IHE common layer over v2.5.1 — the target under
    /// which <see cref="RoutinglessOru"/> fails and every other fixture here passes.
    /// </param>
    private static async Task<ReceivedNotification> NotificationFor(string message, bool validate = false)
    {
        List<InMemoryTransport> endpoints = [];
        await using ReceiverManager manager = new(_ =>
        {
            InMemoryTransport listener = InMemoryTransport.Listener();
            endpoints.Add(listener);
            return listener;
        });

        TaskCompletionSource<ReceivedNotification> received = new(TaskCreationOptions.RunContinuationsAsynchronously);
        manager.MessageReceived += (_, n) => received.TrySetResult(n);

        await manager.StartAsync(Guid.NewGuid(), new ReceiverOptions
        {
            Transport = new TransportOptions
            {
                Protocol = Protocol.Tcp,
                Role = TransportRole.Server,
                Port = 0,
                Framing = Framing.Mllp,
            },
            ValidateOnReceive = validate,
            Standard = new Hl7Standard(Hl7Version.V251, [new AppliedProfile(IheProfileCatalogue.ItiCommon)]),
        });

        ITransportChannel ch = await endpoints[0].ConnectAsync();
        await new MllpCodec().SendAsync(ch, Encoding.UTF8.GetBytes(message));

        return await received.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// The sender's own control id and timestamp reach the feed.
    /// </summary>
    /// <remarks>
    /// MSH-10 is the id an acknowledgement names in MSA-2, so without it on the row a correlation finding
    /// reports two ids the operator cannot see. Both expectations are literals lifted from the fixture rather
    /// than re-derived from the parser, so an extraction that reads the wrong position fails here.
    /// </remarks>
    [Fact]
    public async Task CarriesTheControlIdAndTheMessagesOwnTimestamp()
    {
        ReceivedNotification n = await NotificationFor(Oru);

        Assert.Equal("MSGA1B2", n.ControlId);
        Assert.Equal(new DateTimeOffset(2024, 1, 2, 3, 4, 5, TimeSpan.Zero), n.MessageTime);
    }

    /// <summary>
    /// Both routing pairs are reported, each read from the message rather than from this receiver.
    /// </summary>
    /// <remarks>
    /// MSH-5/6 say who the sender *addressed*, which is not necessarily who received it — a message can arrive
    /// at a receiver it was never meant for, and that is precisely the case worth seeing on a feed. So this
    /// asserts the fixture’s literals rather than anything about the receiver’s own configuration.
    /// </remarks>
    [Fact]
    public async Task CarriesBothRoutingPairsFromTheMessage()
    {
        ReceivedNotification n = await NotificationFor(Oru);

        Assert.Equal("App|Fac", n.Sender);
        Assert.Equal("R|RF", n.Receiver);
    }

    [Fact]
    public async Task AnUnparseableMessageReportsNoRouting()
    {
        ReceivedNotification n = await NotificationFor("this is not an HL7 message");

        // Empty either side of the separator: no MSH means no routing, reported as absence rather than as a
        // plausible-looking pair.
        Assert.Equal("|", n.Sender);
        Assert.Equal("|", n.Receiver);
    }

    /// <summary>
    /// The message's timestamp is distinct from when it arrived.
    /// </summary>
    /// <remarks>
    /// The pair is the point — the gap between them is transit and replay timing — so a wiring mistake that fed
    /// the arrival instant into both fields would look entirely healthy on a single-field assertion. The fixture
    /// is dated 2024, so the two cannot coincide.
    /// </remarks>
    [Fact]
    public async Task TheMessageTimeIsNotTheArrivalTime()
    {
        ReceivedNotification n = await NotificationFor(Oru);

        Assert.NotEqual(n.ReceivedAtUtc, n.MessageTime);
    }

    [Fact]
    public async Task CarriesThePatientIdentifierFromTheFirstRepetitionOfPid3()
    {
        ReceivedNotification n = await NotificationFor(WithRepeatingPatientId);

        Assert.Equal("PAT100", n.PatientId);
    }

    [Fact]
    public async Task AMessageWithNoPidReportsNoPatientIdentifier()
    {
        ReceivedNotification n = await NotificationFor("this is not an HL7 message");

        Assert.Equal(string.Empty, n.PatientId);
    }

    [Fact]
    public async Task AMessageWithNoTimestampReportsNoneRatherThanASentinel()
    {
        ReceivedNotification n = await NotificationFor(NoTimestampOru);

        Assert.Null(n.MessageTime);
        Assert.Equal("MSGNOTS", n.ControlId);
    }

    /// <summary>
    /// An unparseable message reports no id and no timestamp, rather than inventing them.
    /// </summary>
    /// <remarks>
    /// The trap this pair of fields exists around. The receiver builds a stand-in <c>ParsedMessage</c> for input
    /// it cannot parse, and that stand-in's <c>StartTime</c> is <em>now</em> — so forwarding it unguarded would
    /// report the moment of receipt as the timestamp the sender wrote. That value looks completely plausible,
    /// which is exactly why nothing else would catch it.
    /// </remarks>
    [Fact]
    public async Task AnUnparseableMessageReportsNeitherIdNorTimestamp()
    {
        ReceivedNotification n = await NotificationFor("this is not an HL7 message");

        Assert.Equal(string.Empty, n.ControlId);
        Assert.Null(n.MessageTime);
    }

    /// <summary>
    /// The row says which acknowledgement went back, not merely that one did.
    /// </summary>
    /// <remarks>
    /// The code is the receiver's own verdict on the message — AE when validating it found an error, AR when it
    /// could not be parsed — so a feed that said only "sent" hid exactly the rows an operator is looking for. The
    /// sent feed already shows the code it read back, so the two directions of the pair read alike.
    /// </remarks>
    [Fact]
    public async Task ReportsTheAcceptCodeForAMessageItAccepted()
    {
        ReceivedNotification n = await NotificationFor(Oru, validate: true);

        Assert.Equal(AckCode.AA, n.Ack);
    }

    [Fact]
    public async Task ReportsTheErrorCodeForAMessageThatFailedValidation()
    {
        ReceivedNotification n = await NotificationFor(RoutinglessOru, validate: true);

        Assert.Equal(AckCode.AE, n.Ack);
    }

    /// <summary>
    /// Input that is not HL7 at all, checked on receipt, is reported as refused rather than as accepted.
    /// </summary>
    /// <remarks>
    /// The parser is lenient and does not throw on it, so what refuses it is validation — which is why this is AE
    /// and not AR. The case worth pinning is the one an operator would otherwise read as healthy: a reply went
    /// back, and without the code the row could not say it was a refusal.
    /// </remarks>
    [Fact]
    public async Task ReportsARefusalForInputThatIsNotHl7WhenCheckingOnReceipt()
    {
        ReceivedNotification n = await NotificationFor("this is not an HL7 message", validate: true);

        Assert.Equal(AckCode.AE, n.Ack);
    }

    /// <summary>
    /// A sender that asked for no acknowledgement gets none, and the row says so rather than naming a code.
    /// </summary>
    /// <remarks>
    /// The receiver still reaches a verdict on the message — it is parsed, validated and recorded all the same —
    /// but nothing went on the wire, so reporting a code would claim a reply the sender never received.
    /// </remarks>
    [Fact]
    public async Task ReportsNoAcknowledgementWhenTheSenderAskedForNone()
    {
        ReceivedNotification n = await NotificationFor(NoAckWantedOru);

        Assert.Equal(AckCode.NoAck, n.Ack);
    }

    #endregion
}
