using SynapticLens.Core.Net;
using SynapticLens.Hl7.Core.Codecs;
using SynapticLens.Hl7.Core.Tests.Common;
using SynapticLens.TestSupport;

namespace SynapticLens.Hl7.Core.Tests;

public class RawCodecTests
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public async Task SendWritesPayloadAndParsesNextChunkAsAck()
    {
        ScriptedChannel ch = new(CodecTestHelpers.Ack("AE"));

        SendResult result = await new RawCodec().SendAsync(ch, CodecTestHelpers.Bytes("MSG"));

        Assert.Equal(AckCode.AE, result.Code);
        Assert.Equal("MSG", CodecTestHelpers.Text(ch.Sent[0]));
    }

    [Fact]
    public async Task SendToAPeerThatClosesBeforeReplyingFailsAsPeerClosed()
    {
        ScriptedChannel ch = new(); // ReceiveAsync returns 0: over TCP, the peer closed

        TransportFailureException failure = await Assert.ThrowsAsync<TransportFailureException>(
            () => new RawCodec().SendAsync(ch, CodecTestHelpers.Bytes("MSG")));

        Assert.Equal("PeerClosed", failure.Kind);
        Assert.Equal(new Dictionary<string, string> { ["remote"] = "in-memory" }, failure.Parameters);
    }

    [Fact]
    public async Task SendTimesOutToNoAckWhenNoReplyArrives()
    {
        ScriptedChannel ch = new() { BlockWhenDrained = true };

        SendResult result = await new RawCodec { AckTimeoutMs = 50 }.SendAsync(ch, CodecTestHelpers.Bytes("MSG"));

        Assert.Equal(AckCode.NoAck, result.Code);
    }

    [Fact]
    public async Task ReceiveLoopHandlesEachChunkUntilClosedAndSendsAcks()
    {
        ScriptedChannel ch = new(CodecTestHelpers.Bytes("A"), CodecTestHelpers.Bytes("B")); // then EOF

        List<string> seen = [];
        await new RawCodec().ReceiveLoopAsync(ch, (m, _) =>
        {
            seen.Add(CodecTestHelpers.Text(m));
            return Task.FromResult<byte[]?>(CodecTestHelpers.Bytes("ack"));
        });

        Assert.Equal(["A", "B"], seen);
        Assert.Equal(2, ch.Sent.Count);
    }

    [Fact]
    public async Task ReceiveLoopSkipsSendingWhenHandlerReturnsNull()
    {
        ScriptedChannel ch = new(CodecTestHelpers.Bytes("A"));

        await new RawCodec().ReceiveLoopAsync(ch, (_, _) => Task.FromResult<byte[]?>(null));

        Assert.Empty(ch.Sent);
    }

    #endregion
}
