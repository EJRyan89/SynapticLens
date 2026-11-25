using System.Net.Sockets;

namespace SynapticLens.Core.Net;

/// <summary>
/// <see cref="ITransportChannel"/> backed by a duplex <see cref="Stream"/> (NetworkStream or SslStream)
/// over a TCP socket. Send writes-and-flushes; Receive reads available bytes.
/// </summary>
internal sealed class StreamChannel : ITransportChannel
{
    #region Non-Public Data Members

    private readonly TcpClient _client;
    private readonly Stream _stream;

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    public StreamChannel(TcpClient client, Stream stream, string remote)
    {
        _client = client;
        _stream = stream;
        RemoteDescription = remote;
    }

    public string RemoteDescription { get; }

    public bool IsConnected
        => _client.Connected;

    public async ValueTask SendAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
    {
        await _stream.WriteAsync(data, ct).ConfigureAwait(false);
        await _stream.FlushAsync(ct).ConfigureAwait(false);
    }

    public ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default)
        => _stream.ReadAsync(buffer, ct);

    public async ValueTask DisposeAsync()
    {
        try
        {
            await _stream.DisposeAsync().ConfigureAwait(false);
        }
        catch
        {
            /* best effort */
        }
        _client.Dispose();
    }

    #endregion
}
