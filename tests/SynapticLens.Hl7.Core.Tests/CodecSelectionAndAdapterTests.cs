using SynapticLens.Core.Models;
using SynapticLens.Core.Net;
using SynapticLens.Hl7.Core.Codecs;
using SynapticLens.Hl7.Core.Tests.Common;
using SynapticLens.TestSupport;

namespace SynapticLens.Hl7.Core.Tests;

public class CodecSelectionAndAdapterTests
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void SelectsCodecByProtocolAndFraming()
    {
        Assert.IsType<HttpCodec>(Hl7Codecs.For(new TransportOptions { Protocol = Protocol.Http }));
        Assert.IsType<DatagramCodec>(Hl7Codecs.For(new TransportOptions { Protocol = Protocol.Udp }));
        Assert.IsType<RawCodec>(
            Hl7Codecs.For(new TransportOptions { Protocol = Protocol.Tcp, Framing = Framing.Raw }));
        Assert.IsType<MllpCodec>(
            Hl7Codecs.For(new TransportOptions { Protocol = Protocol.Tcp, Framing = Framing.Mllp }));
    }

    [Fact]
    public async Task CodecMessageChannelDelegatesSendToTheCodec()
    {
        ScriptedChannel ch = new(CodecTestHelpers.Ack("AA"));
        await using CodecMessageChannel mc = new(new HttpCodec(), ch);

        SendResult result = await mc.SendAsync(CodecTestHelpers.Bytes("X"));

        Assert.Equal(AckCode.AA, result.Code);
        Assert.Equal("X", CodecTestHelpers.Text(ch.Sent[0]));
    }

    #endregion
}
