using System.Net;
using SynapticLens.Core.Models;

namespace SynapticLens.Core.Net;

/// <summary>
/// How wide a Server-role listener's reach is, which is a different question from which address it binds.
/// </summary>
internal enum ServerBindScope
{
    /// <summary>
    /// Every interface, both address families — the <c>+</c> and <c>*</c> spellings.
    /// </summary>
    AnyInterface,

    /// <summary>
    /// Loopback only, reachable from this machine and nowhere else.
    /// </summary>
    Loopback,

    /// <summary>
    /// One address the caller named.
    /// </summary>
    Specific,
}

/// <summary>
/// Where a Server-role endpoint binds. <c>Address</c> is set only for <see cref="ServerBindScope.Specific"/>;
/// the other scopes are answered per transport, since each stack spells them differently.
/// </summary>
internal sealed record ServerBind(ServerBindScope Scope, IPAddress? Address);

/// <summary>
/// Reads <see cref="TransportOptions.Host"/> for a listener, for all three transports.
/// </summary>
/// <remarks>
/// Shared rather than decided per transport, because it was decided per transport and they disagreed: HTTP read
/// the host while TCP and UDP bound every interface unconditionally, so a receiver's reach depended on which
/// protocol it spoke. What each stack does with the answer still differs — Kestrel can bind both loopbacks on
/// one port and a single socket cannot — but the answer itself is one.
/// </remarks>
internal static class ServerBinding
{
    #region Non-Public Data Members

    /// <summary>
    /// The spellings meaning "every interface", carried over from the HTTP listener's prefix vocabulary.
    /// </summary>
    private static readonly string[] Wildcards = ["+", "*"];

    /// <summary>
    /// The name meaning loopback. Matched case-insensitively, as host names are.
    /// </summary>
    private const string LoopbackName = "localhost";

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// Where a listener configured with <paramref name="options"/> should bind.
    /// </summary>
    /// <remarks>
    /// An unrecognised host throws rather than falling back. A listener that quietly binds somewhere other than
    /// where it was told is indistinguishable from a working one until a device fails to reach it, and the value
    /// that gets it wrong is a typo in an address — exactly the case a fallback hides.
    /// </remarks>
    /// <param name="options">The endpoint's configuration; only <see cref="TransportOptions.Host"/> is read.</param>
    /// <returns>The scope, and the address where the scope names one.</returns>
    internal static ServerBind For(TransportOptions options)
    {
        string? host = options.Host;
        if (string.IsNullOrWhiteSpace(host) || string.Equals(host, LoopbackName, StringComparison.OrdinalIgnoreCase))
        {
            return new ServerBind(ServerBindScope.Loopback, null);
        }

        if (Wildcards.Contains(host, StringComparer.Ordinal))
        {
            return new ServerBind(ServerBindScope.AnyInterface, null);
        }

        if (IPAddress.TryParse(host, out IPAddress? address))
        {
            return new ServerBind(ServerBindScope.Specific, address);
        }

        throw TransportFailures.HostNotBindable(host, LoopbackName);
    }

    /// <summary>
    /// The address a plain socket binds for <paramref name="bind"/>.
    /// </summary>
    /// <remarks>
    /// <see cref="IPAddress.IPv6Any"/> for the wildcard, not <see cref="IPAddress.Any"/>, which is IPv4 alone —
    /// it only reaches both families once <see cref="IsDualStack"/> has been honoured on the socket.
    /// </remarks>
    /// <param name="bind">The scope to resolve.</param>
    /// <returns>The address to bind.</returns>
    internal static IPAddress SocketAddressFor(ServerBind bind)
        => bind.Scope switch
        {
            ServerBindScope.AnyInterface => IPAddress.IPv6Any,
            ServerBindScope.Loopback => IPAddress.Loopback,
            _ => bind.Address!,
        };

    /// <summary>
    /// Whether the socket must accept both address families.
    /// </summary>
    /// <remarks>
    /// True for the wildcard alone. Dual mode is a property of a socket bound to an <em>unspecified</em> IPv6
    /// address: one bound to <c>::1</c> never accepts IPv4 whatever the flag says, so setting it there would
    /// claim a reach the socket does not have.
    /// </remarks>
    /// <param name="bind">The scope to resolve.</param>
    /// <returns>True where the socket should be dual-stack.</returns>
    internal static bool IsDualStack(ServerBind bind)
        => bind.Scope == ServerBindScope.AnyInterface;

    #endregion

    #region Public Interface

    #endregion
}
