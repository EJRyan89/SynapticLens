using System.Net.Sockets;
using SynapticLens.Core.Failures;
using SynapticLens.Core.Net;
using SynapticLens.Core.Refusals;

namespace SynapticLens.Core.Tests;

/// <summary>
/// The transports name every failure whose sentence this application writes, and <see cref="FailureReason"/>
/// carries that name to a descriptor.
/// </summary>
/// <remarks>
/// <para>
/// The kinds and parameters are asserted against literals, never against <see cref="TransportFailureKinds"/>: a
/// test comparing a constant with itself passes whatever the constant becomes, and the value is the wire token a
/// renderer's catalogue is keyed by. The constants' values are pinned by the API's vocabulary test.
/// </para>
/// <para>
/// Nothing here opens a socket. The throw sites that need a real transport are asserted in
/// <c>TransportTests</c>, the one file the socket rule lets construct one, and <c>HostNotBindable</c> lives with
/// the rest of the bind mapping, in <c>ServerBindingTests</c>.
/// </para>
/// </remarks>
public class TransportFailureTests
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public async Task ABindThatOutlastsItsTimeoutIsNamedBindTimedOut()
    {
        TaskCompletionSource<int> neverBinds = new(TaskCreationOptions.RunContinuationsAsynchronously);

        TransportFailureException failure = await Assert.ThrowsAsync<TransportFailureException>(
            () => neverBinds.Task.WaitForBindAsync(TimeSpan.FromMilliseconds(1500)));

        Assert.Equal("BindTimedOut", failure.Kind);
        Assert.Equal(new Dictionary<string, string> { ["seconds"] = "1.5" }, failure.Parameters);
        Assert.IsType<TimeoutException>(failure.InnerException);
    }

    [Fact]
    public async Task WaitingForABindStillCancelsAsACancellation()
    {
        // A stop landing before the bind is not a fault, and both directions tell the two apart by type.
        TaskCompletionSource<int> neverBinds = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenSource stop = new();
        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => neverBinds.Task.WaitForBindAsync(TimeSpan.FromSeconds(30), stop.Token));
    }

    [Fact]
    public async Task WaitingForABindReturnsThePortItBound()
        => Assert.Equal(51234, await Task.FromResult(51234).WaitForBindAsync(TimeSpan.FromSeconds(30)));

    [Fact]
    public void APeerThatClosesIsNamedPeerClosedWithTheRemoteItWas()
    {
        TransportFailureException failure = TransportFailures.PeerClosed("10.0.0.5:2575");

        Assert.Equal("PeerClosed", failure.Kind);
        Assert.Equal(new Dictionary<string, string> { ["remote"] = "10.0.0.5:2575" }, failure.Parameters);
        Assert.Equal("10.0.0.5:2575 closed the connection.", failure.Message);
    }

    [Fact]
    public void ANamedFailureKeepsItsKindParametersAndSentence()
    {
        TransportFailureException failure = new(
            "ConnectFailed", "Could not connect.", new Dictionary<string, string> { ["host"] = "h", ["port"] = "1" });

        FailureReason reason = FailureReason.Of(failure);

        Assert.Equal("ConnectFailed", reason.Kind);
        Assert.Equal(new Dictionary<string, string> { ["host"] = "h", ["port"] = "1" }, reason.Params);
        Assert.Equal("Could not connect.", reason.Detail);
    }

    [Fact]
    public void AnUnnamedFailureKeepsOnlyItsText()
    {
        // The operating system's own text, already in the reader's language: nothing to name, nothing lost.
        FailureReason reason = FailureReason.Of(new SocketException((int)SocketError.ConnectionRefused));

        Assert.Null(reason.Kind);
        Assert.Empty(reason.Params);
        Assert.Equal(new SocketException((int)SocketError.ConnectionRefused).Message, reason.Detail);
    }

    [Fact]
    public void ARefusalIsReadTheSameWay()
    {
        // A refusal names itself through the same interface, so a descriptor that ever records one keeps the name.
        NotFoundRefusal refusal = new("UnknownStream", "Unknown stream 's1'.", new Dictionary<string, string> { ["id"] = "s1" });

        FailureReason reason = FailureReason.Of(refusal);

        Assert.Equal("UnknownStream", reason.Kind);
        Assert.Equal(new Dictionary<string, string> { ["id"] = "s1" }, reason.Params);
    }

    #endregion
}
