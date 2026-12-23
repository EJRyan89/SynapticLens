using System.Text;
using SynapticLens.Conformance.Tests.Common;
using SynapticLens.Core.Net;
using SynapticLens.Hl7.Core.Codecs;

namespace SynapticLens.Conformance.Tests;

/// <summary>
/// §5 — Transport framing. Each transport carries HL7 differently; these are the guarantees a peer on the
/// other end of the wire depends on.
/// </summary>
public class FramingConformanceTests
{
    #region Non-Public Data Members

    private const byte StartBlock = 0x0B;
    private const byte EndBlock = 0x1C;
    private const byte CarriageReturn = 0x0D;

    private const string Message = "MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A01|MSG1|P|2.5\rPID|1||X";

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// An MLLP-wrapped ACK, as a peer would put on the wire.
    /// </summary>
    private static byte[] WrappedAck()
    {
        byte[] ack = Encoding.UTF8.GetBytes("MSH|^~\\&|R|F|S|SF|20240101||ACK|1|P|2.5\rMSA|AA|MSG1\r");
        return [StartBlock, .. ack, EndBlock, CarriageReturn];
    }

    /// <summary>
    /// <paramref name="text"/> as the wire would deliver it: a run of reads, each small enough for the codec's
    /// buffer, which is what a body larger than one read looks like to the codec.
    /// </summary>
    private static byte[][] InChunks(string text)
        => [.. Encoding.UTF8.GetBytes(text).Chunk(4096)];

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    [Requirement(ConformanceRequirements.FramingMllpWrapsAndExtracts)]
    public async Task OverMllpAMessageIsWrappedInTheBlockMarkersOnSend()
    {
        WireChannel channel = new(WrappedAck());
        await new MllpCodec().SendAsync(channel, Encoding.UTF8.GetBytes(Message));

        byte[] sent = Assert.Single(channel.Sent);
        Assert.Equal(StartBlock, sent[0]); // <VT> ...
        Assert.Equal(EndBlock, sent[^2]); // ... <FS>
        Assert.Equal(CarriageReturn, sent[^1]); // ... <CR>
        Assert.Equal(Message, Encoding.UTF8.GetString(sent[1..^2])); // payload unchanged in between
    }

    [Fact]
    [Requirement(ConformanceRequirements.FramingMllpWrapsAndExtracts)]
    public void OverMllpTheBlockMarkersAreStrippedOnReceive()
    {
        MllpFrameReader reader = new();
        reader.Append(WrappedAck());

        Assert.True(reader.TryRead(out byte[] extracted));
        Assert.StartsWith("MSH", Encoding.UTF8.GetString(extracted), StringComparison.Ordinal);
        Assert.DoesNotContain(StartBlock, extracted);
        Assert.DoesNotContain(EndBlock, extracted);
    }

    [Fact]
    [Requirement(ConformanceRequirements.FramingMllpBuffersPartialReads)]
    public void OverMllpAMessageSplitAcrossReadsIsReassembledNotTruncated()
    {
        byte[] whole = WrappedAck();
        MllpFrameReader reader = new();
        reader.Append(whole.AsSpan(..10)); // first TCP read: a partial frame

        Assert.False(reader.TryRead(out _)); // no complete frame yet: nothing rather than a truncated message

        reader.Append(whole.AsSpan(10..)); // second read completes it
        Assert.True(reader.TryRead(out byte[] complete));
        Assert.Equal(whole.Length - 3, complete.Length); // the whole payload, markers removed
    }

    [Fact]
    [Requirement(ConformanceRequirements.FramingMllpSeparatesBackToBackMessages)]
    public void OverMllpTwoMessagesInOneReadAreRecoveredSeparately()
    {
        // A busy sender can put two whole frames into a single TCP read; both must come back out.
        MllpFrameReader reader = new();
        reader.Append([.. WrappedAck(), .. WrappedAck()]);

        Assert.True(reader.TryRead(out byte[] first));
        Assert.True(reader.TryRead(out byte[] second));
        Assert.Equal(Encoding.UTF8.GetString(first), Encoding.UTF8.GetString(second));
        Assert.False(reader.TryRead(out _)); // and nothing spurious left behind
    }

    [Fact]
    [Requirement(ConformanceRequirements.FramingMllpResyncsOnStartBlock)]
    public void OverMllpAFrameCutShortByAStartBlockIsDroppedAndTheNextArrivesWhole()
    {
        byte[] abandoned = Encoding.UTF8.GetBytes("MSH|^~\\&|R|F|S|SF|2024"); // a write the sender gave up on
        MllpFrameReader reader = new();
        reader.Append([StartBlock, .. abandoned, .. WrappedAck()]);

        Assert.True(reader.TryRead(out byte[] delivered));
        Assert.Equal(WrappedAck()[1..^2], delivered); // the next message, with nothing glued to its front
        Assert.False(reader.TryRead(out _));
    }

    [Fact]
    [Requirement(ConformanceRequirements.FramingMllpBoundsFrameSize)]
    public void OverMllpAFrameLargerThanSixteenMebibytesIsRefused()
    {
        const int Limit = 16 * 1024 * 1024; // pinned as a literal, not read from the constant under test
        MllpFrameReader reader = new();
        reader.Append([StartBlock, .. new byte[Limit]]); // exactly the limit, still open: held

        Assert.Throws<InvalidDataException>(() => reader.Append([(byte)'A'])); // one byte more: refused
    }

    [Fact]
    [Requirement(ConformanceRequirements.FramingMllpBoundsFrameSize)]
    public void OverMllpBytesOutsideAFrameAreNeverHeld()
    {
        MllpFrameReader reader = new(maxFrameBytes: 64);
        reader.Append(new byte[10_000]); // far past the limit, but no start block: noise, discarded as it arrives
        reader.Append(WrappedAck());

        Assert.True(reader.TryRead(out byte[] delivered)); // the frame after it fits the limit, and arrives
        Assert.Equal(WrappedAck()[1..^2], delivered);
    }

    [Fact]
    [Requirement(ConformanceRequirements.FramingRawSendsUnframed)]
    public async Task OverRawTcpAMessageIsSentWithNoFramingAdded()
    {
        WireChannel channel = new(Encoding.UTF8.GetBytes("MSH|^~\\&|R|F|S|SF|20240101||ACK|1|P|2.5\rMSA|AA|MSG1\r"));
        await new RawCodec().SendAsync(channel, Encoding.UTF8.GetBytes(Message));

        byte[] sent = Assert.Single(channel.Sent);
        Assert.Equal(Message, Encoding.UTF8.GetString(sent)); // byte-for-byte, no markers
    }

    [Theory]
    [Requirement(ConformanceRequirements.FramingTcpPeerCloseFailsTheSend)]
    [InlineData("mllp", false)]
    [InlineData("mllp", true)]
    [InlineData("raw", false)]
    public async Task OverTcpAPeerThatClosesBeforeAcknowledgingFailsTheSendByName(string framing, bool partOfAReply)
    {
        // A zero-byte read over TCP is the peer's close, and so is a close cut into the middle of an MLLP reply.
        // Either reading as NoAck would report a message as sent to a peer that is gone, and leave the stream
        // running until a later write failed.
        IHl7Codec codec = framing == "mllp" ? new MllpCodec() : new RawCodec();
        byte[] cutOff = [StartBlock, .. Encoding.UTF8.GetBytes("MSH|")];
        WireChannel channel = partOfAReply ? new(cutOff) : new();

        TransportFailureException failure = await Assert.ThrowsAsync<TransportFailureException>(
            () => codec.SendAsync(channel, Encoding.UTF8.GetBytes(Message)));

        Assert.Equal("PeerClosed", failure.Kind);
        Assert.Equal("in-memory", failure.Parameters["remote"]);
    }

    [Fact]
    [Requirement(ConformanceRequirements.FramingDatagramIsOneMessagePerPacket)]
    public async Task OverUdpEachDatagramCarriesExactlyOneWholeMessage()
    {
        WireChannel channel = new(Encoding.UTF8.GetBytes("MSH|^~\\&|R|F|S|SF|20240101||ACK|1|P|2.5\rMSA|AA|MSG1\r"));
        await new DatagramCodec().SendAsync(channel, Encoding.UTF8.GetBytes(Message));

        byte[] sent = Assert.Single(channel.Sent); // exactly one send == one datagram
        Assert.Equal(Message, Encoding.UTF8.GetString(sent)); // the whole message, unframed
    }

    [Fact]
    [Requirement(ConformanceRequirements.FramingHttpPostsAndReadsBody)]
    public async Task OverHttpTheMessageIsTheRequestBodyAndTheAckIsTheResponseBody()
    {
        WireChannel channel = new(Encoding.UTF8.GetBytes("MSH|^~\\&|R|F|S|SF|20240101||ACK|1|P|2.5\rMSA|AA|MSG1\r"));

        SendResult result = await new HttpCodec().SendAsync(channel, Encoding.UTF8.GetBytes(Message));

        Assert.Equal(Message, Encoding.UTF8.GetString(Assert.Single(channel.Sent))); // sent as the body
        Assert.Equal(AckCode.AA, result.Code); // ack read back from the response body
    }

    [Fact]
    [Requirement(ConformanceRequirements.FramingHttpReadsWholeBodyUpToBound)]
    public async Task OverHttpABodyDeliveredAcrossSeveralReadsIsReadWhole()
    {
        string request = Message + "\rNTE|1||" + new string('a', 80 * 1024);
        string ack = "MSH|^~\\&|R|F|S|SF|20240101||ACK|1|P|2.5\rMSA|AA|MSG1\rNTE|1||" + new string('b', 80 * 1024);
        string? ingress = null;

        WireChannel egress = new(InChunks(ack));
        SendResult result = await new HttpCodec().SendAsync(egress, Encoding.UTF8.GetBytes(request));
        WireChannel inbound = new(InChunks(request));
        await new HttpCodec().ReceiveLoopAsync(inbound, (message, _) =>
        {
            ingress = Encoding.UTF8.GetString(message);
            return Task.FromResult<byte[]?>(null);
        });

        Assert.Equal(AckCode.AA, result.Code);
        Assert.Equal(ack, Encoding.UTF8.GetString(result.RawResponse!)); // the whole acknowledgement
        Assert.Equal(request, ingress); // the whole request body
    }

    [Fact]
    [Requirement(ConformanceRequirements.FramingHttpReadsWholeBodyUpToBound)]
    public void TheHttpBodyBoundIsSixteenMebibytesAsForMllp()
    {
        // Pinned against a literal: the bound is a promise a peer sizes its messages by, so a changed value has
        // to fail here and not just move. Behaviour at the bound needs sockets, which this suite does not open
        // (see TransportTests in Core.Tests).
        Assert.Equal(16 * 1024 * 1024, TransportLimits.MaxMessageBytes);
        Assert.Equal(16 * 1024 * 1024, new MllpCodec().MaxFrameBytes);
    }

    #endregion
}
