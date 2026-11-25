using SynapticLens.Core.Models;

namespace SynapticLens.Core.Net;

/// <summary>
/// Establishes <see cref="ITransportChannel"/>s in one of two roles. Role is independent of data
/// direction, so a Simulator may listen (Server) and a Receiver may dial out (Client).
/// </summary>
public interface ITransportEndpoint : IAsyncDisposable
{
    #region Public Interface

    /// <summary>
    /// Whether this endpoint dials out (Client) or accepts connections (Server).
    /// </summary>
    TransportRole Role { get; }

    /// <summary>
    /// Client/Initiator: open a single channel to the configured remote.
    /// Throws <see cref="InvalidOperationException"/> if the endpoint is a Listener.
    /// </summary>
    Task<ITransportChannel> OpenAsync(CancellationToken ct = default);

    /// <summary>
    /// Server/Listener: bind and surface each incoming channel to <paramref name="onChannel"/>.
    /// The handler typically runs a receive loop; the endpoint owns the accept loop until cancelled.
    /// Throws <see cref="InvalidOperationException"/> if the endpoint is an Initiator.
    /// </summary>
    /// <remarks>
    /// <b>Disposal leaves nothing bound, whichever order the two arrive in.</b> A listener bound before disposal
    /// is stopped by it; a call that binds after — or during — one throws <see cref="ObjectDisposedException"/>
    /// and stops what it had just opened, rather than leaving a live socket nobody holds a reference to. It
    /// holds for every transport, so disposing an endpoint is sufficient to end a listener and
    /// <paramref name="ct"/> is not also required.
    /// </remarks>
    Task ListenAsync(Func<ITransportChannel, CancellationToken, Task> onChannel, CancellationToken ct = default);

    /// <summary>
    /// Live count of currently-open accepted channels (Server role); 0/1 for Client.
    /// </summary>
    int ActiveConnections { get; }

    /// <summary>
    /// Completes with the port the listener actually bound, once it is accepting.
    /// </summary>
    /// <remarks>
    /// Two things at once, because they are the same moment: <em>where</em> the endpoint bound and <em>that</em>
    /// it is ready. Awaiting this is what lets a caller configure <see cref="TransportOptions.Port"/> as
    /// 0 and let the operating system assign — the only way to take a port without racing whoever takes the next
    /// one — and what lets it dial in without guessing how long binding takes.
    /// <para>
    /// It <b>faults</b> if binding fails and is <b>cancelled</b> if the endpoint is disposed before it binds, so
    /// a waiter is never left hanging on a listener that will not arrive: the reason surfaces as the reason,
    /// rather than as somebody else's timeout.
    /// </para>
    /// <para>
    /// Client role never completes it. A client binds nothing, so there is no port to report and reporting the
    /// configured one would state a fact that is not true.
    /// </para>
    /// </remarks>
    Task<int> ListeningPort { get; }

    #endregion
}
