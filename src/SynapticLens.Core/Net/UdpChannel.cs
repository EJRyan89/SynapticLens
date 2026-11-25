using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;

namespace SynapticLens.Core.Net;

/// <summary>
/// A datagram channel. Outbound: a connected client sends to its remote; a bound server replies to the most
/// recent sender. Inbound: each <see cref="ReceiveAsync"/> yields exactly one datagram.
/// </summary>
/// <remarks>
/// A file of its own rather than a private type nested in <see cref="UdpTransport"/>, matching
/// <see cref="StreamChannel"/> and the two HTTP channels.
/// </remarks>
internal sealed class UdpChannel : ITransportChannel
{
    #region Non-Public Data Members

    private readonly UdpClient _udp;
    private readonly Action _onDispose;
    private readonly Channel<byte[]> _inbound = Channel.CreateUnbounded<byte[]>();
    private readonly CancellationTokenSource _cts = new();
    private IPEndPoint? _lastSender;

    #endregion

    #region Non-Public Properties/Methods

    private async Task PumpAsync()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                UdpReceiveResult result = await _udp.ReceiveAsync(_cts.Token).ConfigureAwait(false);
                _lastSender = result.RemoteEndPoint;
                await _inbound.Writer.WriteAsync(result.Buffer, _cts.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _inbound.Writer.TryComplete(ex);
        }
    }

    #endregion

    #region Public Interface

    public UdpChannel(UdpClient udp, string remote, Action onDispose)
    {
        _udp = udp;
        _onDispose = onDispose;
        RemoteDescription = remote;
        _ = PumpAsync();
    }

    public string RemoteDescription { get; }
    public bool IsConnected
        => true;

    public async ValueTask SendAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
    {
        // Connected client: Send() uses the connected remote. Bound server: reply to last sender.
        if (_lastSender is not null && _udp.Client.RemoteEndPoint is null)
        {
            await _udp.SendAsync(data, _lastSender, ct).ConfigureAwait(false);
        }
        else
        {
            await _udp.SendAsync(data, ct).ConfigureAwait(false);
        }
    }

    public async ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        try
        {
            byte[] datagram = await _inbound.Reader.ReadAsync(ct).ConfigureAwait(false);
            int n = Math.Min(datagram.Length, buffer.Length);
            datagram.AsSpan(0, n).CopyTo(buffer.Span);
            return n;
        }
        catch (ChannelClosedException)
        {
            return 0;
        }
    }

    public ValueTask DisposeAsync()
    {
        _cts.Cancel();
        _udp.Dispose();
        _onDispose();
        return ValueTask.CompletedTask;
    }

    #endregion
}
