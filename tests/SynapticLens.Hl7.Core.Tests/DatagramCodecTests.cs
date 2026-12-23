using SynapticLens.Core.Net;
using SynapticLens.Hl7.Core.Codecs;
using SynapticLens.Hl7.Core.Tests.Common;
using SynapticLens.TestSupport;

namespace SynapticLens.Hl7.Core.Tests;

public class DatagramCodecTests
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public async Task SendParsesReplyDatagramAsAck()
    {
        ScriptedChannel ch = new(CodecTestHelpers.Ack("AR"));

        SendResult result = await new DatagramCodec().SendAsync(ch, CodecTestHelpers.Bytes("MSG"));

        Assert.Equal(AckCode.AR, result.Code);
        Assert.Equal("MSG", CodecTestHelpers.Text(ch.Sent[0]));
    }

    [Fact]
    public async Task SendTimesOutToNoAckWhenNoReplyDatagram()
    {
        ScriptedChannel ch = new() { BlockWhenDrained = true };

        SendResult result = await new DatagramCodec { AckTimeoutMs = 50 }.SendAsync(ch, CodecTestHelpers.Bytes("MSG"));

        Assert.Equal(AckCode.NoAck, result.Code);
    }

    [Fact]
    public async Task SendThatReadsNothingBackIsNoAckBecauseUdpHasNoClose()
    {
        // Unlike the TCP codecs, a zero-byte read here is an empty datagram or a channel that has stopped, not a
        // peer closing — UDP has no connection to close — so it stays best-effort.
        ScriptedChannel ch = new();

        SendResult result = await new DatagramCodec().SendAsync(ch, CodecTestHelpers.Bytes("MSG"));

        Assert.Equal(AckCode.NoAck, result.Code);
    }

    [Fact]
    public async Task ReceiveLoopSendsAckWhenSendAcksEnabled()
    {
        ScriptedChannel ch = new(CodecTestHelpers.Bytes("MSG"));

        await new DatagramCodec().ReceiveLoopAsync(ch, (_, _) =>
            Task.FromResult<byte[]?>(CodecTestHelpers.Bytes("ack")));

        Assert.Single(ch.Sent);
    }

    [Fact]
    public async Task ReceiveLoopSuppressesAckWhenSendAcksDisabled()
    {
        ScriptedChannel ch = new(CodecTestHelpers.Bytes("MSG"));

        await new DatagramCodec { SendAcks = false }.ReceiveLoopAsync(ch, (_, _) =>
            Task.FromResult<byte[]?>(CodecTestHelpers.Bytes("ack")));

        Assert.Empty(ch.Sent); // handler produced an ack, but SendAcks=false suppresses the reply
    }

    #endregion
}
