using System.Text.RegularExpressions;
using SynapticLens.Architecture.Tests.Common;

namespace SynapticLens.Architecture.Tests;

/// <summary>
/// A test reaches the network only where the network is what the test is about.
/// </summary>
/// <remarks>
/// The counterpart to <see cref="TestsDoNotTouchTheDiskTests"/>, and it works for the same reason: the concrete
/// types are greppable names, while the abstraction the rest of the suite should use —
/// <c>ITransportEndpoint</c> — is not one of them. Production code takes that abstraction already, so unlike the
/// file system there was nothing to introduce; <c>TestSupport/InMemoryTransport</c> is simply the in-memory
/// implementation of it.
/// <para>
/// A real socket costs determinism rather than time: a firewall prompt, a CI sandbox that may not permit binds,
/// and multi-second connect backoff whenever a test wants a connection to *fail*. A Client-role stream on a
/// substitute skips all of it.
/// </para>
/// <para>
/// **The boundary is the whole point.** Network semantics are exactly where a double becomes fiction:
/// partial-read reassembly, MLLP framing across a segment boundary, datagram boundaries, connection reset, the
/// bind/port contract, and TLS handshakes, which an in-memory pipe cannot perform at all. Those keep real
/// sockets and are listed below. Replace a socket only where it is *incidental* — reached through to get at a
/// lifecycle, a status transition, or an acknowledgement decision.
/// </para>
/// <para>
/// **Scope: unit-test projects under <c>tests/</c>.** <c>SourceTree.TestFiles()</c> enumerates that tree, and the
/// exception list below is keyed by file name — which works only while every entry is a considered, countable
/// exception. The Playwright smoke suite (<c>app/smoke/</c>) is deliberately outside it: driving the packaged app
/// over real sockets, real disk and real processes is its entire premise, so it is out of scope by construction
/// rather than by exemption. **If a C# smoke helper is ever added under <c>tests/</c>, exclude it at the project
/// level** — listing its files here one by one would empty this list of meaning.
/// </para>
/// </remarks>
public partial class TestsDoNotOpenSocketsTests
{
    #region Non-Public Data Members

    // Why each may, and none of these says "not got to it yet".
    //   TransportTests.cs          — the transports' own tests: roles, TLS, mTLS, the thing itself.
    //   ListeningPortTests.cs      — the bind/port contract, which is a claim about real sockets or nothing.
    //   CodecTests.cs              — framing across a real stream, where a chunk boundary is the subject.
    //   ReceiverBindingTests.cs    — the receiver's binding half, split out from ReceiverTests for this rule.
    //   ServerRoleStreamTests.cs   — a Server-role stream announcing its port and accepting a real peer.
    //   PromoteStandardTests.cs    — Api integration: drives the receiver through the same DI singleton the
    //                                promote endpoint resolves, so the real graph is what is being tested.
    //   TransportFactoryTests.cs   — constructs an endpoint per protocol to assert the mapping. It never binds:
    //                                a transport opens nothing until ListenAsync or OpenAsync. Listed because
    //                                the pattern cannot see that, not because it touches the network.
    //   ParentDeathProcessTests.cs — the real apphost as a child process, with a real peer socket for a running
    //                                stream to send to: that the stream's connection ends with the process is the
    //                                claim, and a substitute transport inside the test process cannot make it.
    //   TestsDoNotOpenSocketsTests.cs — this file has to contain the pattern in order to search for it.
    private static readonly string[] MayOpenSockets =
    [
        "TransportTests.cs",
        "ListeningPortTests.cs",
        "CodecTests.cs",
        "ReceiverBindingTests.cs",
        "ServerRoleStreamTests.cs",
        "PromoteStandardTests.cs",
        "TransportFactoryTests.cs",
        "ParentDeathProcessTests.cs",
        "TestsDoNotOpenSocketsTests.cs",
    ];

    #endregion

    #region Non-Public Properties/Methods

    // Construction of a concrete transport or a raw listener, in both spellings C# allows — `new TcpTransport(…)`
    // and the target-typed `TcpTransport x = new(…)` this codebase prefers — plus the factory that builds one.
    // Deliberately not a bare type name: LayeringTests says `typeof(TransportFactory)` to get an assembly and
    // names the transports in string literals, and neither of those opens anything.
    //
    // It matches source text, comments included — deliberately, because a comment-stripper precise enough to be
    // trusted here is more machinery than the rule is worth, and a sloppy one would hide real uses rather than
    // just prose. So phrase a comment about this so it does not spell out a construction: InMemoryTransport's
    // own summary tripped this rule by explaining what it stands in for, and now says it in words instead.
    [GeneratedRegex(
        @"new\s+(?:Tcp|Udp|Http)Transport\b" +
        @"|(?:Tcp|Udp|Http)Transport\s+\w+\s*=\s*new\b" +
        @"|\bTransportFactory\.Create\b" +
        @"|new\s+(?:TcpListener|HttpListener)\b")]
    private static partial Regex OpensARealSocket();

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void OnlyTheTestsAboutTheNetworkReachForIt()
    {
        string[] offenders =
        [
            .. SourceTree.TestFiles()
                .Where(f => !MayOpenSockets.Contains(Path.GetFileName(f), StringComparer.Ordinal))
                .Where(f => OpensARealSocket().IsMatch(File.ReadAllText(f)))
                .Select(f => Path.GetFileName(f))
                .Order(StringComparer.Ordinal),
        ];

        Assert.Empty(offenders);
    }

    #endregion
}
