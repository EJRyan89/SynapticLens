namespace SynapticLens.Core.Net;

/// <summary>
/// A duplex byte pipe to one peer. Protocol-agnostic: TCP wraps a (optionally TLS) socket stream,
/// UDP maps one datagram per send/receive, HTTP wraps a single request/response exchange.
/// HL7 framing (MLLP, etc.) is layered on top by codecs in Hl7.Core.
/// </summary>
public interface ITransportChannel : IAsyncDisposable
{
    #region Public Interface

    /// <summary>
    /// Send raw bytes to the peer.
    /// </summary>
    ValueTask SendAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default);

    /// <summary>
    /// Read the next chunk of inbound bytes into <paramref name="buffer"/>.
    /// Returns the number of bytes read, or 0 when the channel is closed by the peer.
    /// A datagram transport returns one whole datagram per call; HTTP delivers a body across as many calls as it
    /// takes, then 0.
    /// </summary>
    ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default);

    /// <summary>
    /// Whether the channel is currently connected to the peer.
    /// </summary>
    bool IsConnected { get; }

    /// <summary>
    /// A stable identifier for the remote peer (e.g. "127.0.0.1:54321"), for status/logging.
    /// </summary>
    string RemoteDescription { get; }

    #endregion
}
