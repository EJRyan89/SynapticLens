using SynapticLens.Core.Models;
using SynapticLens.Core.Net;

namespace SynapticLens.Core.Tests;

/// <summary>
/// Every <see cref="Protocol"/> gets its own transport, and UDP refuses the encryption it does not have.
/// </summary>
/// <remarks>
/// <see cref="TransportFactory.Create"/> ends in <c>_ => new TcpTransport(options)</c>, which is deliberate — TCP is
/// the documented default — but it also means a protocol added to the enum and forgotten here would silently
/// become TCP rather than failing. The analyzer rule for that (IDE0072, "populate switch") does not fit this
/// codebase: several other switches use their default arm as real, correct behaviour for every unnamed member,
/// so enabling it would force noise arms there. This test buys the same safety for the one place it matters.
/// <para>
/// Distinctness is the assertion rather than a hardcoded map, so adding a protocol *and* its transport keeps the
/// test green with no edit, while adding only the protocol turns two entries into <c>TcpTransport</c> and fails.
/// </para>
/// </remarks>
public class TransportFactoryTests
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void EveryProtocolMapsToATransportOfItsOwn()
    {
        Protocol[] protocols = Enum.GetValues<Protocol>();

        string[] transports =
        [
            .. protocols.Select(p =>
                TransportFactory.Create(new TransportOptions { Protocol = p }, certs: null).GetType().Name),
        ];

        Assert.Equal(protocols.Length, transports.Distinct(StringComparer.Ordinal).Count());
    }

    /// <summary>
    /// UDP built with <see cref="TransportOptions.Encrypted"/> refuses to dial, named, rather than sending
    /// plaintext under a descriptor that reports encryption.
    /// </summary>
    [Fact]
    public async Task AnEncryptedUdpClientIsRefusedAsEncryptionUnsupported()
    {
        await using ITransportEndpoint client = TransportFactory.Create(
            new TransportOptions
            {
                Protocol = Protocol.Udp,
                Role = TransportRole.Client,
                Host = "127.0.0.1",
                Port = 9,
                Encrypted = true,
            },
            certs: null);

        TransportFailureException failure =
            await Assert.ThrowsAsync<TransportFailureException>(() => client.OpenAsync());

        Assert.Equal("EncryptionUnsupported", failure.Kind);
        Assert.Equal(new Dictionary<string, string> { ["protocol"] = "UDP" }, failure.Parameters);
    }

    /// <summary>
    /// UDP built with <see cref="TransportOptions.Encrypted"/> refuses to listen, named, and binds nothing.
    /// </summary>
    /// <remarks>
    /// <see cref="ITransportEndpoint.ListeningPort"/> is asserted as well as the listen, because it is what a
    /// stream's and a receiver's start wait on: a listener that bound anyway would read <c>Listening</c> over a
    /// plaintext socket.
    /// </remarks>
    [Fact]
    public async Task AnEncryptedUdpListenerIsRefusedAsEncryptionUnsupported()
    {
        await using ITransportEndpoint server = TransportFactory.Create(
            new TransportOptions { Protocol = Protocol.Udp, Role = TransportRole.Server, Port = 0, Encrypted = true },
            certs: null);
        using CancellationTokenSource stop = new();

        Exception thrown = await Assert.ThrowsAnyAsync<Exception>(
            () => server.ListenAsync((_, _) => Task.CompletedTask, stop.Token).WaitAsync(TimeSpan.FromSeconds(30)));
        Exception awaited = await Assert.ThrowsAnyAsync<Exception>(
            () => server.ListeningPort.WaitAsync(TimeSpan.FromSeconds(30)));

        Assert.Equal("EncryptionUnsupported", Assert.IsType<TransportFailureException>(thrown).Kind);
        Assert.Equal("EncryptionUnsupported", Assert.IsType<TransportFailureException>(awaited).Kind);
    }

    #endregion
}
