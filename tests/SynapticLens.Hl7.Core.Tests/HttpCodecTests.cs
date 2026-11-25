using SynapticLens.Core.Net;
using SynapticLens.Hl7.Core.Codecs;
using SynapticLens.Hl7.Core.Tests.Common;
using SynapticLens.TestSupport;

namespace SynapticLens.Hl7.Core.Tests;

public class HttpCodecTests
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public async Task SendPostsBodyAndParsesResponseAck()
    {
        ScriptedChannel ch = new(CodecTestHelpers.Ack("AA"));

        SendResult result = await new HttpCodec().SendAsync(ch, CodecTestHelpers.Bytes("PING"));

        Assert.Equal(AckCode.AA, result.Code);
        Assert.Equal("PING", CodecTestHelpers.Text(ch.Sent[0])); // message sent as the POST body
    }

    [Fact]
    public async Task SendWithEmptyResponseIsNoAck()
    {
        ScriptedChannel ch = new(); // drained -> ReceiveAsync returns 0

        SendResult result = await new HttpCodec().SendAsync(ch, CodecTestHelpers.Bytes("X"));

        Assert.Equal(AckCode.NoAck, result.Code);
    }

    [Fact]
    public async Task ReceiveLoopInvokesHandlerAndSendsItsAck()
    {
        ScriptedChannel ch = new(CodecTestHelpers.Bytes("REQBODY"));
        string? seen = null;

        await new HttpCodec().ReceiveLoopAsync(ch, (m, _) =>
        {
            seen = CodecTestHelpers.Text(m);
            return Task.FromResult<byte[]?>(CodecTestHelpers.Bytes("ACKBODY"));
        });

        Assert.Equal("REQBODY", seen);
        Assert.Equal("ACKBODY", CodecTestHelpers.Text(ch.Sent[0]));
    }

    [Fact]
    public async Task ReceiveLoopSendsEmptyBodyWhenHandlerReturnsNull()
    {
        ScriptedChannel ch = new(CodecTestHelpers.Bytes("REQ"));

        await new HttpCodec().ReceiveLoopAsync(ch, (_, _) => Task.FromResult<byte[]?>(null));

        Assert.Empty(ch.Sent[0]); // still responds, with an empty body
    }

    [Fact]
    public async Task ReceiveLoopWithNoRequestDoesNothing()
    {
        ScriptedChannel ch = new(); // no request body
        bool called = false;

        await new HttpCodec().ReceiveLoopAsync(ch, (_, _) =>
        {
            called = true;
            return Task.FromResult<byte[]?>(null);
        });

        Assert.False(called);
        Assert.Empty(ch.Sent);
    }

    [Fact]
    public async Task ReceiveLoopDeliversABodySpreadAcrossManyReadsWhole()
    {
        byte[][] chunks = [.. Enumerable.Range(0, 20).Select(i => CodecTestHelpers.Bytes(new string((char)('A' + i), 4096)))];
        string expected = string.Concat(chunks.Select(CodecTestHelpers.Text)); // 80 KiB, past one 64 KiB read
        ScriptedChannel ch = new(chunks);
        string? seen = null;

        await new HttpCodec().ReceiveLoopAsync(ch, (m, _) =>
        {
            seen = CodecTestHelpers.Text(m);
            return Task.FromResult<byte[]?>(null);
        });

        Assert.Equal(expected, seen);
    }

    [Fact]
    public async Task SendReadsAnAcknowledgementSpreadAcrossReadsWhole()
    {
        byte[] ack = CodecTestHelpers.Ack("AA");
        int half = ack.Length / 2;
        ScriptedChannel ch = new(ack[..half], ack[half..]);

        SendResult result = await new HttpCodec().SendAsync(ch, CodecTestHelpers.Bytes("PING"));

        Assert.Equal(AckCode.AA, result.Code);
        Assert.Equal(CodecTestHelpers.Text(ack), CodecTestHelpers.Text(result.RawResponse!));
    }

    #endregion
}
