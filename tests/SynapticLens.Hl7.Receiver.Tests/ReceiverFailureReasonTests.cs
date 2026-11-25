using NSubstitute;
using SynapticLens.Core.Models;
using SynapticLens.Core.Net;
using SynapticLens.Hl7.Receiver.Models;
using SynapticLens.TestSupport;

namespace SynapticLens.Hl7.Receiver.Tests;

/// <summary>
/// A receiver keeps its failure's name where the failure has one, so the row can say it in the reader's language.
/// </summary>
/// <remarks>
/// The Simulator's <c>StreamFailureDetailTests</c> make the same claim on the other side of the pair. An
/// operating-system failure keeps no name, and <c>ReceiverBindingTests</c> covers that against a real socket.
/// </remarks>
public class ReceiverFailureReasonTests
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    private static ReceiverOptions Dialling()
        => new()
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

    private static ITransportEndpoint Refuses(Exception failure)
    {
        ITransportEndpoint endpoint = Substitute.For<ITransportEndpoint>();
        endpoint.Role.Returns(TransportRole.Client);
        endpoint.OpenAsync(Arg.Any<CancellationToken>()).Returns<Task<ITransportChannel>>(_ => throw failure);
        return endpoint;
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public async Task ADialThatFailsKeepsItsNameAndParametersOnTheDescriptor()
    {
        TransportFailureException refused = new(
            "ConnectFailed",
            "Could not connect to 127.0.0.1:9 after retries.",
            new Dictionary<string, string> { ["host"] = "127.0.0.1", ["port"] = "9" });
        await using ReceiverEndpoint receiver = new("r1", Guid.NewGuid(), Dialling(), _ => Refuses(refused));

        await receiver.StartAsync();
        // A client's dial runs off the start, so the failure lands after it returns.
        await Wait.Until(() => receiver.Status == ReceiverStatus.Error, 10_000);

        ReceiverDescriptor described = receiver.Descriptor;
        Assert.Equal("ConnectFailed", described.Failure?.Kind);
        Assert.Equal(new Dictionary<string, string> { ["host"] = "127.0.0.1", ["port"] = "9" }, described.Failure?.Params);
        Assert.Equal("Could not connect to 127.0.0.1:9 after retries.", described.Failure?.Detail);
    }

    [Fact]
    public async Task StoppingClearsTheReason()
    {
        await using ReceiverEndpoint receiver = new(
            "r1", Guid.NewGuid(), Dialling(), _ => Refuses(new IOException("refused")));
        await receiver.StartAsync();
        await Wait.Until(() => receiver.Failure is not null, 10_000);

        await receiver.StopAsync();

        Assert.Null(receiver.Descriptor.Failure);
    }

    #endregion
}
