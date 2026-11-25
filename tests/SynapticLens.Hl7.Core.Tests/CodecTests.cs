using System.Text;
using SynapticLens.Core.Net;
using SynapticLens.Hl7.Core.Codecs;

namespace SynapticLens.Hl7.Core.Tests;

public class MllpCodecTests
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public async Task EgressToIngressRoundtripOverLoopbackTcp()
    {
        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(10));
        TaskCompletionSource<string> serverGot = new();
        MllpCodec codec = new();

        await using TcpTransport server = new(
            new SynapticLens.Core.Models.TransportOptions { Role = SynapticLens.Core.Models.TransportRole.Server, Port = 0 });
        _ = server.ListenAsync((ch, ct) => codec.ReceiveLoopAsync(ch, (msg, _) =>
        {
            serverGot.TrySetResult(Encoding.UTF8.GetString(msg));
            // reply with an AA ACK
            string ack = "MSH|^~\\&|R|F|S|SF|20240101||ACK|1|P|2.5\rMSA|AA|MSG1\r";
            return Task.FromResult<byte[]?>(Encoding.UTF8.GetBytes(ack));
        }, ct), cts.Token);

        int port = await server.ListeningPort.WaitAsync(cts.Token);
        await using TcpTransport client = new(
            new SynapticLens.Core.Models.TransportOptions { Role = SynapticLens.Core.Models.TransportRole.Client, Host = "127.0.0.1", Port = port });
        await using ITransportChannel ch = await client.OpenAsync(cts.Token);

        SendResult result = await codec.SendAsync(ch, Encoding.UTF8.GetBytes("PING"), cts.Token);

        Assert.Equal("PING", await serverGot.Task.WaitAsync(cts.Token));
        Assert.Equal(AckCode.AA, result.Code);
    }

    [Fact]
    public async Task HttpEgressToIngressCarriesBodiesOverSixtyFourKibibytesWhole()
    {
        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(10));
        TaskCompletionSource<string> serverGot = new();
        HttpCodec codec = new();
        string message = "MSH|^~\\&|S|F|R|RF|20240101||ORU^R01|MSG1|P|2.5\rNTE|1||" + new string('x', 100 * 1024);
        string ack = "MSH|^~\\&|R|F|S|SF|20240101||ACK|1|P|2.5\rMSA|AA|MSG1\rNTE|1||" + new string('y', 100 * 1024);

        await using HttpTransport server = new(
            new SynapticLens.Core.Models.TransportOptions
            {
                Protocol = SynapticLens.Core.Models.Protocol.Http,
                Role = SynapticLens.Core.Models.TransportRole.Server,
                Host = "localhost",
                Port = 0,
                HttpPath = "/hl7"
            });
        _ = server.ListenAsync((ch, ct) => codec.ReceiveLoopAsync(ch, (msg, _) =>
        {
            serverGot.TrySetResult(Encoding.UTF8.GetString(msg));
            return Task.FromResult<byte[]?>(Encoding.UTF8.GetBytes(ack));
        }, ct), cts.Token);

        int port = await server.ListeningPort.WaitAsync(cts.Token);
        await using HttpTransport client = new(
            new SynapticLens.Core.Models.TransportOptions
            {
                Protocol = SynapticLens.Core.Models.Protocol.Http,
                Role = SynapticLens.Core.Models.TransportRole.Client,
                Host = "127.0.0.1",
                Port = port,
                HttpPath = "/hl7"
            });
        await using ITransportChannel channel = await client.OpenAsync(cts.Token);

        SendResult result = await codec.SendAsync(channel, Encoding.UTF8.GetBytes(message), cts.Token);

        Assert.Equal(message, await serverGot.Task.WaitAsync(cts.Token));
        Assert.Equal(ack, Encoding.UTF8.GetString(result.RawResponse!));
        Assert.Equal(AckCode.AA, result.Code);
    }

    #endregion
}
