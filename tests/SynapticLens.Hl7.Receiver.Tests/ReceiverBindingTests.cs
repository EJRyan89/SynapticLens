using System.Text;
using SynapticLens.Core.Models;
using SynapticLens.Core.Net;
using SynapticLens.Hl7.Core.Codecs;
using SynapticLens.Hl7.Core.Models;
using SynapticLens.Hl7.Receiver.Models;
using SynapticLens.TestSupport;

namespace SynapticLens.Hl7.Receiver.Tests;

/// <summary>
/// The receiver tests that bind real sockets, because binding is what they are about.
/// </summary>
/// <remarks>
/// Split from <see cref="ReceiverTests"/>, which runs on <c>InMemoryTransport</c>. The division is the boundary
/// the seam is only safe within: where the transport layer's own behaviour is the subject — the port contract, a
/// bind that cannot succeed, and one round trip per protocol proving the wire path end to end — a double would
/// assert our own assumptions back at us. Everything that merely *reaches through* a socket to get at a
/// receiver's status transitions or an ACK decision lives in the other file.
/// <para>
/// This file is named in <c>Architecture.Tests/TestsDoNotOpenSocketsTests</c>. Adding a test here is therefore a
/// deliberate act, which is the point of the split: the exemption is one file rather than the whole suite.
/// </para>
/// </remarks>
public class ReceiverBindingTests
{
    #region Non-Public Data Members

    private const string Oru =
        "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01|MSG1|P|2.5\rPID|1||X^^^MRN\rOBR|1\rOBX|1|NM|HR||72";

    #endregion

    #region Non-Public Properties/Methods

    private static ReceiverOptions Listening(int port)
        => new()
        {
            Transport = new TransportOptions
            {
                Protocol = Protocol.Tcp,
                Role = TransportRole.Server,
                Port = port,
                Framing = Framing.Mllp,
            },
        };

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public async Task AReceiverStartedOnPortZeroReportsThePortItBound()
    {
        await using ReceiverManager manager = new();

        ReceiverDescriptor desc = await manager.StartAsync(Guid.NewGuid(), Listening(0));

        Assert.NotEqual(0, desc.Port);
        Assert.Equal(ReceiverStatus.Listening, desc.Status);

        // The number has to be usable, not merely non-zero — connecting to it is what proves it describes the
        // socket rather than something plausible.
        await using TcpTransport client = new(new TransportOptions
        {
            Protocol = Protocol.Tcp,
            Role = TransportRole.Client,
            Host = "127.0.0.1",
            Port = desc.Port,
        });
        await using ITransportChannel ch = await client.OpenAsync();
        SendResult result = await new MllpCodec().SendAsync(ch, Encoding.UTF8.GetBytes(Oru));

        Assert.Equal(AckCode.AA, result.Code);
    }

    [Fact]
    public async Task TwoReceiversOnPortZeroAreDistinguishable()
    {
        // A receiver has no user-given name, so protocol/role/port is its identity in the UI. Two of them both
        // reporting 0 would be indistinguishable, which is the user-visible reason this change exists.
        await using ReceiverManager manager = new();

        ReceiverDescriptor first = await manager.StartAsync(Guid.NewGuid(), Listening(0));
        ReceiverDescriptor second = await manager.StartAsync(Guid.NewGuid(), Listening(0));

        Assert.NotEqual(first.Port, second.Port);
    }

    [Fact]
    public async Task AnExplicitlyConfiguredPortIsStillWhatIsReported()
    {
        // The field's meaning must not shift for anyone who names a port: it reports what is in effect, and for
        // an explicit configuration those are the same number.
        await using ReceiverManager manager = new();
        ReceiverDescriptor probe = await manager.StartAsync(Guid.NewGuid(), Listening(0));
        int wanted = probe.Port;
        await manager.StopAsync(probe.ReceiverId);

        ReceiverDescriptor desc = await manager.StartAsync(Guid.NewGuid(), Listening(wanted));

        Assert.Equal(wanted, desc.Port);
    }

    [Fact]
    public async Task ABindThatCannotSucceedIsReportedByTheStartItself()
    {
        // Reporting Listening and flipping to Error a moment later would show a caller reading the start response
        // a state that was never true.
        await using ReceiverManager manager = new();
        ReceiverDescriptor holder = await manager.StartAsync(Guid.NewGuid(), Listening(0));

        ReceiverDescriptor contender = await manager.StartAsync(Guid.NewGuid(), Listening(holder.Port));

        Assert.Equal(ReceiverStatus.Error, contender.Status);
        // The operating system's own text for a port in use: already in the reader's language, so it travels
        // unnamed and is shown as written.
        Assert.Null(contender.Failure?.Kind);
        Assert.False(string.IsNullOrWhiteSpace(contender.Failure?.Detail));
    }

    [Fact]
    public async Task StoppedReceiverCanBeReconfiguredToANewPort()
    {
        await using ReceiverManager manager = new();
        ReceiverDescriptor desc = await manager.StartAsync(Guid.NewGuid(), new ReceiverOptions
        {
            Transport = new TransportOptions { Protocol = Protocol.Tcp, Role = TransportRole.Server, Port = 0, Framing = Framing.Mllp, HttpPath = "/a" }
        });

        await manager.StopAsync(desc.ReceiverId);
        manager.Reconfigure(desc.ReceiverId, new TransportOptions { Protocol = Protocol.Tcp, Role = TransportRole.Server, Port = 0, Framing = Framing.Mllp, HttpPath = "/b" });
        Assert.Equal("/b", manager.Get(desc.ReceiverId)!.Descriptor.Transport.HttpPath);

        // Restarting rebinds, and the new binding has to be real — reachable, not merely reported.
        await manager.StartAsync(desc.ReceiverId);
        int rebound = manager.Get(desc.ReceiverId)!.Descriptor.Port;
        await using TcpTransport client = new(new TransportOptions { Protocol = Protocol.Tcp, Role = TransportRole.Client, Host = "127.0.0.1", Port = rebound });
        await using ITransportChannel ch = await client.OpenAsync();

        Assert.Equal(AckCode.AA, (await new MllpCodec().SendAsync(ch, Encoding.UTF8.GetBytes(Oru))).Code);
    }

    [Fact]
    public async Task TcpRoundtripParsesAcksAndCaptures()
    {
        // One of the two wire anchors. The in-memory seam hands over whole chunks, so nothing there exercises
        // MLLP across a segment boundary; this keeps a real socket under the whole path so the substitution
        // cannot quietly become the only thing tested.
        await using ReceiverManager manager = new();
        Guid workspaceId = Guid.NewGuid();
        ReceiverDescriptor desc = await manager.StartAsync(workspaceId, new ReceiverOptions
        {
            Transport = new TransportOptions { Protocol = Protocol.Tcp, Role = TransportRole.Server, Port = 0, Framing = Framing.Mllp }
        });

        await using TcpTransport client = new(new TransportOptions { Protocol = Protocol.Tcp, Role = TransportRole.Client, Host = "127.0.0.1", Port = desc.Port });
        await using ITransportChannel ch = await client.OpenAsync();
        MllpCodec codec = new();

        SendResult r1 = await codec.SendAsync(ch, Encoding.UTF8.GetBytes(Oru));
        SendResult r2 = await codec.SendAsync(ch, Encoding.UTF8.GetBytes(Oru));

        Assert.Equal(AckCode.AA, r1.Code);
        Assert.Equal(AckCode.AA, r2.Code);
        await Wait.Until(() => manager.Get(desc.ReceiverId)!.Capture.Count >= 2);
        Assert.Equal("ORU^R01", manager.Get(desc.ReceiverId)!.Capture.Snapshot().Messages[0].MsgType);
    }

    [Fact]
    public async Task HttpRoundtripParsesAndAcks()
    {
        // The other wire anchor. HTTP's channel is one request/response rather than a stream, so it is a
        // genuinely different path through the receiver and worth a socket of its own.
        await using ReceiverManager manager = new();
        Guid workspaceId = Guid.NewGuid();
        ReceiverDescriptor desc = await manager.StartAsync(workspaceId, new ReceiverOptions
        {
            Transport = new TransportOptions { Protocol = Protocol.Http, Role = TransportRole.Server, Host = "localhost", Port = 0, HttpPath = "/hl7" }
        });
        await Wait.Until(() => manager.Get(desc.ReceiverId)!.Status == ReceiverStatus.Listening);

        // 127.0.0.1 rather than "localhost": an assigned port binds IPv4 loopback alone, because Kestrel rejects
        // dynamic binding on localhost. Dialling by name would resolve ::1 first and stall before falling back.
        await using HttpTransport client = new(new TransportOptions { Protocol = Protocol.Http, Role = TransportRole.Client, Host = "127.0.0.1", Port = desc.Port, HttpPath = "/hl7" });
        await using ITransportChannel ch = await client.OpenAsync();
        SendResult result = await new HttpCodec().SendAsync(ch, Encoding.UTF8.GetBytes(Oru));

        Assert.Equal(AckCode.AA, result.Code);
        await Wait.Until(() => manager.Get(desc.ReceiverId)!.Capture.Count >= 1);
    }

    [Fact]
    public async Task HttpReceiverCapturesAMessageOverSixtyFourKibibytesWhole()
    {
        await using ReceiverManager manager = new();
        Guid workspaceId = Guid.NewGuid();
        ReceiverDescriptor desc = await manager.StartAsync(workspaceId, new ReceiverOptions
        {
            Transport = new TransportOptions { Protocol = Protocol.Http, Role = TransportRole.Server, Host = "localhost", Port = 0, HttpPath = "/hl7" }
        });
        await Wait.Until(() => manager.Get(desc.ReceiverId)!.Status == ReceiverStatus.Listening);
        string message = Oru + "|" + new string('x', 100 * 1024);

        await using HttpTransport client = new(new TransportOptions { Protocol = Protocol.Http, Role = TransportRole.Client, Host = "127.0.0.1", Port = desc.Port, HttpPath = "/hl7" });
        await using ITransportChannel ch = await client.OpenAsync();
        SendResult result = await new HttpCodec().SendAsync(ch, Encoding.UTF8.GetBytes(message));

        Assert.Equal(AckCode.AA, result.Code);
        await Wait.Until(() => manager.Get(desc.ReceiverId)!.Capture.Count >= 1);
        ParsedMessage captured = Assert.Single(manager.Get(desc.ReceiverId)!.Capture.Snapshot().Messages);
        Assert.Equal(message, captured.Raw);
        Assert.Equal(Encoding.UTF8.GetByteCount(message), captured.ByteLength);
    }

    #endregion
}
