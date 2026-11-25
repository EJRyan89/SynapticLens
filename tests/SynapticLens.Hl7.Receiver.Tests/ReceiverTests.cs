using System.Text;
using SynapticLens.Core.Models;
using SynapticLens.Core.Net;
using SynapticLens.Core.Refusals;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Codecs;
using SynapticLens.Hl7.Core.Models;
using SynapticLens.Hl7.Receiver.Models;
using SynapticLens.Hl7.Receiver.Sinks;
using SynapticLens.TestSupport;

namespace SynapticLens.Hl7.Receiver.Tests;

/// <summary>
/// The receiver's behaviour, over an in-memory transport.
/// </summary>
/// <remarks>
/// Every test here reaches *through* a connection to get at something else — a status transition, an
/// acknowledgement decision, what ended up in the capture buffer. None of them is about the socket, so none of
/// them uses one: `InMemoryTransport` removes the firewall prompt, the dependence on a sandbox that permits
/// binds, and the connect backoff when a test wants a connection that fails.
/// <para>
/// The transport options still name a protocol and framing, because the *codec* is chosen from them
/// (`Hl7Codecs.For`) and the receiver genuinely speaks MLLP here. Only the endpoint is swapped.
/// </para>
/// <para>
/// What binding actually does lives in <see cref="ReceiverBindingTests"/>, on real sockets.
/// </para>
/// </remarks>
public class ReceiverTests
{
    #region Non-Public Data Members

    private const string Oru =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01|MSG1|P|2.5\rPID|1||X^^^MRN\rOBR|1\rOBX|1|NM|HR||72";

    // Valid ORU except MSH-3..6 (sending/receiving app + facility) are empty — the fields IHE raises to R+.
    private const string RoutinglessOru =
        "MSH|^~\\&|||||20240101120000||ORU^R01|MSG1|P|2.5\rPID|1||X\rOBR|1\rOBX|1|NM|HR||72";

    // MSH-15 (accept) NE and MSH-16 (application) NE: the sender wants no acknowledgement of any kind.
    private const string NoAckWantedOru =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01|MSGN|P|2.5|||NE|NE\rPID|1||X^^^MRN\rOBR|1\rOBX|1|NM|HR||72";

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// A manager whose receivers listen in memory, plus the endpoints it handed out, in start order.
    /// </summary>
    /// <remarks>
    /// The list is how a test reaches the listener a given receiver is using — the factory runs inside
    /// <c>StartAsync</c>, so there is no other moment to capture it. Local to the test, never static: a shared
    /// one would leak connections between tests, which the no-shared-state rule exists to prevent.
    /// </remarks>
    private static (ReceiverManager Mgr, List<InMemoryTransport> Endpoints) InMemoryManager()
    {
        List<InMemoryTransport> endpoints = [];
        ReceiverManager manager = new(_ =>
        {
            InMemoryTransport listener = InMemoryTransport.Listener();
            endpoints.Add(listener);
            return listener;
        });
        return (manager, endpoints);
    }

    private static ReceiverOptions Listening(Hl7Standard? standard = null, bool validate = false)
        => new()
        {
            Transport = new TransportOptions
            {
                Protocol = Protocol.Tcp,
                Role = TransportRole.Server,
                Port = 0,
                Framing = Framing.Mllp,
            },
            ValidateOnReceive = validate,
            Standard = standard ?? Hl7Standard.Default,
        };

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public async Task AClientRoleReceiverStartsWithoutWaitingToBind()
    {
        // A client binds nothing, so its ListeningPort never completes — awaiting it would hang the start
        // forever. Dialling a dead port for real cost fifteen seconds of connect backoff and proved somebody
        // else's retry policy; the dialler completes nothing, which is the contract actually under test.
        await using ReceiverManager manager = new(_ => InMemoryTransport.Dialler(new ScriptedChannel()));
        ReceiverOptions dialOut = new()
        {
            Transport = new TransportOptions
            {
                Protocol = Protocol.Tcp,
                Role = TransportRole.Client,
                Host = "127.0.0.1",
                Port = 9,
                Framing = Framing.Mllp,
            },
        };

        ReceiverDescriptor desc = await manager.StartAsync(Guid.NewGuid(), dialOut).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.NotEqual(ReceiverStatus.Listening, desc.Status);
    }

    [Theory]
    [InlineData(true, AckCode.AE)] // IHE common: MSH-3..6 are required → missing → validation error → reject
    [InlineData(false, AckCode.AA)] // base v2.5: routing fields optional → accepted
    public async Task ReceiverValidatesAgainstItsConfiguredStandard(bool iheCommon, AckCode expected)
    {
        (ReceiverManager manager, List<InMemoryTransport> endpoints) = InMemoryManager();
        await using ReceiverManager owned = manager;
        AppliedProfile[] profiles = iheCommon ? [new AppliedProfile(IheProfileCatalogue.ItiCommon)] : [];
        await manager.StartAsync(Guid.NewGuid(), Listening(new Hl7Standard(Hl7Version.V251, profiles), validate: true));

        ITransportChannel ch = await endpoints[0].ConnectAsync();
        SendResult result = await new MllpCodec().SendAsync(ch, Encoding.UTF8.GetBytes(RoutinglessOru));

        Assert.Equal(expected, result.Code);
    }

    [Fact]
    public async Task ReconfigureIsRefusedWhileListening()
    {
        (ReceiverManager manager, _) = InMemoryManager();
        await using ReceiverManager owned = manager;
        ReceiverDescriptor desc = await manager.StartAsync(Guid.NewGuid(), Listening());

        // Changing a live receiver's transport under it would leave the descriptor describing something the
        // socket is not; the caller has to stop it first, and is told so rather than answered as though it worked.
        InvalidStateRefusal refusal = Assert.Throws<InvalidStateRefusal>(() => manager.Reconfigure(
            desc.ReceiverId, new TransportOptions { Protocol = Protocol.Tcp, Role = TransportRole.Server, Port = 65000 }));

        Assert.Equal("ReceiverNotStopped", refusal.Kind);
        Assert.Equal(0, manager.Get(desc.ReceiverId)!.Descriptor.Transport.Port); // still the configuration it started with
    }

    [Fact]
    public async Task MultipleReceiversRunInParallelAndStopTogether()
    {
        (ReceiverManager manager, _) = InMemoryManager();
        await using ReceiverManager owned = manager;
        Guid workspaceId = Guid.NewGuid();

        ReceiverDescriptor first = await manager.StartAsync(workspaceId, Listening());
        // The second is started for its effect on the count, not for its descriptor.
        _ = await manager.StartAsync(workspaceId, Listening());

        Assert.Equal(2, manager.ListByWorkspace(workspaceId).Count);

        await manager.StopAllAsync(workspaceId);
        Assert.Equal(ReceiverStatus.Stopped, manager.Get(first.ReceiverId)!.Status);
    }

    [Fact]
    public async Task SingleReceiverStopsAndRestartsIndependently()
    {
        (ReceiverManager manager, _) = InMemoryManager();
        await using ReceiverManager owned = manager;
        Guid workspaceId = Guid.NewGuid();

        ReceiverDescriptor keep = await manager.StartAsync(workspaceId, Listening());
        ReceiverDescriptor toggle = await manager.StartAsync(workspaceId, Listening());

        // Stopping one leaves the other listening — the "all or nothing" complaint this feature fixes.
        await manager.StopAsync(toggle.ReceiverId);
        Assert.Equal(ReceiverStatus.Stopped, manager.Get(toggle.ReceiverId)!.Status);
        Assert.Equal(ReceiverStatus.Listening, manager.Get(keep.ReceiverId)!.Status);

        // A stopped receiver stays in the list and can be started again.
        await manager.StartAsync(toggle.ReceiverId);
        Assert.Equal(2, manager.ListByWorkspace(workspaceId).Count);
    }

    [Fact]
    public async Task DoubleStartIsIdempotent()
    {
        (ReceiverManager manager, List<InMemoryTransport> endpoints) = InMemoryManager();
        await using ReceiverManager owned = manager;

        ReceiverDescriptor desc = await manager.StartAsync(Guid.NewGuid(), Listening());

        // Starting an already-listening receiver must not spin up a second endpoint; it stays listening. The
        // endpoint count is the sharper assertion — the status alone would look identical either way. What an
        // unknown id does is ReceiverTransitionTests'.
        await manager.StartAsync(desc.ReceiverId);
        Assert.Equal(ReceiverStatus.Listening, manager.Get(desc.ReceiverId)!.Status);
        Assert.Single(endpoints);
    }

    [Fact]
    public async Task ReceiverStaysSilentWhenNoAcknowledgementWasRequestedButStillReceivesTheMessage()
    {
        (ReceiverManager manager, List<InMemoryTransport> endpoints) = InMemoryManager();
        await using ReceiverManager owned = manager;
        ReceiverDescriptor desc = await manager.StartAsync(Guid.NewGuid(), Listening());

        ITransportChannel ch = await endpoints[0].ConnectAsync();

        // NE/NE: the receiver must put nothing on the wire, so the sender's ACK read times out to NoAck. The
        // short egress timeout is what keeps that cheap instead of waiting the 10s default, and it is scoped
        // to this send on purpose — a timeout picked to make an *absent* reply cheap reads a merely slow one
        // as absent too. Sharing one codec with the answered send below is what failed on a loaded CI runner
        // while passing every local run: expected AA, got NoAck.
        SendResult silent = await new MllpCodec { AckTimeoutMs = 500 }
            .SendAsync(ch, Encoding.UTF8.GetBytes(NoAckWantedOru));
        Assert.Equal(AckCode.NoAck, silent.Code);

        // Suppression is not dropping: the message is still received and captured.
        await Wait.Until(() => manager.Get(desc.ReceiverId)!.Capture.Count >= 1);

        // A message that does want an acknowledgement (original mode) is still answered on the same channel.
        // Default timeout: this reply has to arrive, so waiting for it is the correct behaviour.
        SendResult answered = await new MllpCodec().SendAsync(ch, Encoding.UTF8.GetBytes(Oru));
        Assert.Equal(AckCode.AA, answered.Code);
    }

    [Fact]
    public async Task PromoteReturnsCapturedMessagesForAnalysis()
    {
        (ReceiverManager manager, List<InMemoryTransport> endpoints) = InMemoryManager();
        await using ReceiverManager owned = manager;
        ReceiverDescriptor desc = await manager.StartAsync(Guid.NewGuid(), Listening());

        ITransportChannel ch = await endpoints[0].ConnectAsync();
        await new MllpCodec().SendAsync(ch, Encoding.UTF8.GetBytes(Oru));
        await Wait.Until(() => manager.Get(desc.ReceiverId)!.Capture.Count >= 1);

        IReadOnlyList<ParsedMessage> promoted = manager.Promote(desc.ReceiverId).Messages;
        Assert.Single(promoted);
        Assert.Equal(0, promoted[0].Index);
    }

    [Fact]
    public async Task AReceiverPastItsCaptureCapacityPromotesTheNewestAndSaysHowManyWentBefore()
    {
        (ReceiverManager manager, List<InMemoryTransport> endpoints) = InMemoryManager();
        await using ReceiverManager owned = manager;
        ReceiverDescriptor desc = await manager.StartAsync(Guid.NewGuid(), Listening() with { CaptureCapacity = 2 });

        ITransportChannel ch = await endpoints[0].ConnectAsync();
        foreach (string control in new[] { "FIRST", "SECOND", "THIRD" })
        {
            await new MllpCodec().SendAsync(ch, Encoding.UTF8.GetBytes(Oru.Replace("|MSG1|", $"|{control}|", StringComparison.Ordinal)));
        }

        await Wait.Until(() => manager.Get(desc.ReceiverId)!.MessagesReceived == 3);

        CaptureSnapshot promoted = manager.Promote(desc.ReceiverId);
        Assert.Equal(["SECOND", "THIRD"], promoted.Messages.Select(m => m.Field(Hl7Segments.Msh, 10)));
        Assert.Equal(1, promoted.Dropped);
        Assert.Equal(1, manager.Get(desc.ReceiverId)!.Descriptor.CaptureDropped);
    }

    #endregion
}
