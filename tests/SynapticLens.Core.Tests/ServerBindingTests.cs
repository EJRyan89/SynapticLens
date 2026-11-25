using SynapticLens.Core.Models;
using SynapticLens.Core.Net;

namespace SynapticLens.Core.Tests;

/// <summary>
/// Where a Server-role endpoint binds, decided once for all three transports.
/// </summary>
/// <remarks>
/// A pure mapping, tested without a socket. The branch that matters most is the one a socket test cannot reach
/// cheaply: <c>+</c> means every interface, and exercising that for real would bind every interface in this
/// suite — the Windows Defender Firewall prompt that this whole change exists to stop.
/// <para>
/// The transports' own wiring is asserted over real sockets in <c>ListeningPortTests</c>, which is the named
/// home for the bind contract. This file only pins what the three of them agree to.
/// </para>
/// </remarks>
public class ServerBindingTests
{
    #region Non-Public Properties/Methods

    private static TransportOptions Listener(string? host)
        => new() { Protocol = Protocol.Tcp, Role = TransportRole.Server, Host = host, Port = 0 };

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// An unset or loopback host binds loopback, which is the default a listener gets when nobody chose.
    /// </summary>
    /// <remarks>
    /// Whitespace is included because a text field a user cleared yields <c>" "</c> as readily as <c>""</c>, and
    /// the two must not mean different things. Case-insensitivity is the host-name rule, not a convenience.
    /// </remarks>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("localhost")]
    [InlineData("LocalHost")]
    public void AnUnsetOrLoopbackHostBindsLoopback(string? host)
        => Assert.Equal(ServerBindScope.Loopback, ServerBinding.For(Listener(host)).Scope);

    /// <summary>
    /// The wildcard spellings bind every interface.
    /// </summary>
    /// <remarks>
    /// Both are HTTP's existing vocabulary, kept rather than replaced so a configuration that worked before this
    /// change still means what it meant. <c>0.0.0.0</c> is deliberately not a third spelling — it parses as an
    /// address and is honoured as one.
    /// </remarks>
    [Theory]
    [InlineData("+")]
    [InlineData("*")]
    public void AWildcardHostBindsEveryInterface(string host)
        => Assert.Equal(ServerBindScope.AnyInterface, ServerBinding.For(Listener(host)).Scope);

    /// <summary>
    /// An address is bound as itself, in either family.
    /// </summary>
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("192.168.1.5")]
    [InlineData("::1")]
    [InlineData("0.0.0.0")]
    public void AnAddressIsBoundAsItself(string host)
    {
        ServerBind bind = ServerBinding.For(Listener(host));

        Assert.Equal(ServerBindScope.Specific, bind.Scope);
        Assert.Equal(host, bind.Address!.ToString());
    }

    /// <summary>
    /// A host that is neither a wildcard, nor loopback, nor an address is refused rather than quietly ignored.
    /// </summary>
    /// <remarks>
    /// The failure this prevents is silence: falling back to loopback puts the listener somewhere the user did
    /// not ask for and reports nothing, so a mistyped address reads as a working receiver that no device can
    /// reach. A DNS name is refused for the same reason rather than resolved — a listener binds a local
    /// interface, and a name that resolves elsewhere would fail at the socket with a worse message.
    /// </remarks>
    [Theory]
    [InlineData("192.168.1.500")]
    [InlineData("not a host")]
    [InlineData("example.com")]
    public void AHostThatNamesNoLocalAddressIsRefused(string host)
    {
        TransportFailureException failure =
            Assert.Throws<TransportFailureException>(() => ServerBinding.For(Listener(host)));

        // Named, so a row can say it in the reader's language, and carrying the host that sentence needs.
        Assert.Equal("HostNotBindable", failure.Kind);
        Assert.Equal(new Dictionary<string, string> { ["host"] = host }, failure.Parameters);
        Assert.Contains(host, failure.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The address a socket transport binds for each scope.
    /// </summary>
    /// <remarks>
    /// <c>IPv6Any</c> rather than <c>IPAddress.Any</c> for the wildcard, because <c>Any</c> is IPv4 alone while
    /// Kestrel's <c>ListenAnyIP</c> — what HTTP has always done for <c>+</c> — binds both families. Paired with
    /// <see cref="ServerBinding.IsDualStack"/> below, which is what makes the IPv6 socket accept IPv4 too.
    /// </remarks>
    [Theory]
    [InlineData("+", "::")]
    [InlineData(null, "127.0.0.1")]
    [InlineData("::1", "::1")]
    [InlineData("192.168.1.5", "192.168.1.5")]
    public void ASocketTransportBindsTheAddressTheScopeNames(string? host, string expected)
        => Assert.Equal(
            expected,
            ServerBinding.SocketAddressFor(ServerBinding.For(Listener(host))).ToString());

    /// <summary>
    /// Only the wildcard needs a dual-stack socket.
    /// </summary>
    /// <remarks>
    /// Asserted as a pair rather than only on the true case: a socket bound to <c>::1</c> does <b>not</b> accept
    /// IPv4 however its dual-mode flag is set, so setting it there would advertise a reach the socket does not
    /// have. Loopback binds IPv4 and says so.
    /// </remarks>
    [Theory]
    [InlineData("+", true)]
    [InlineData("*", true)]
    [InlineData(null, false)]
    [InlineData("localhost", false)]
    [InlineData("::1", false)]
    [InlineData("127.0.0.1", false)]
    public void ADualStackSocketIsWantedOnlyForTheWildcard(string? host, bool expected)
        => Assert.Equal(expected, ServerBinding.IsDualStack(ServerBinding.For(Listener(host))));

    #endregion
}
