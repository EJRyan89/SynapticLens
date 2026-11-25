using System.Threading.Channels;
using SynapticLens.Core.Net;

namespace SynapticLens.TestSupport;

/// <summary>
/// Two <see cref="ITransportChannel"/> ends wired back to back: what one sends, the other receives.
/// </summary>
/// <remarks>
/// The second in-memory channel in the shared project, and not a duplicate of <see cref="ScriptedChannel"/>:
/// that one is deliberately one-sided — scripted inbound, recorded outbound — which is right for asserting what
/// a sender produced, and useless for a receiver, which has to read a message *and* write an acknowledgement
/// back to whoever sent it. This is the duplex half, used by <see cref="InMemoryTransport"/>.
/// </remarks>
public sealed class DuplexChannel : ITransportChannel
{
    #region Non-Public Data Members

    private readonly Channel<byte[]> _inbound;
    private readonly Channel<byte[]> _outbound;

    // What is left of an inbound chunk the last read's buffer could not hold. A stream hands the rest to the next
    // read; dropping it made a large message lose its end block and hang whoever waited for the frame to close.
    private ReadOnlyMemory<byte> _remainder = ReadOnlyMemory<byte>.Empty;

    #endregion

    #region Non-Public Properties/Methods

    private DuplexChannel(Channel<byte[]> inbound, Channel<byte[]> outbound)
    {
        _inbound = inbound;
        _outbound = outbound;
    }

    #endregion

    #region Public Interface

    /// <summary>
    /// Creates the two ends of one connection.
    /// </summary>
    public static (ITransportChannel First, ITransportChannel Second) Pair()
    {
        Channel<byte[]> firstToSecond = Channel.CreateUnbounded<byte[]>();
        Channel<byte[]> secondToFirst = Channel.CreateUnbounded<byte[]>();
        return (new DuplexChannel(secondToFirst, firstToSecond), new DuplexChannel(firstToSecond, secondToFirst));
    }

    /// <inheritdoc/>
    public bool IsConnected { get; private set; } = true;

    /// <inheritdoc/>
    public string RemoteDescription
        => "in-memory";

    /// <inheritdoc/>
    public ValueTask SendAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
    {
        _outbound.Writer.TryWrite(data.ToArray());
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Returns 0 once the peer has closed and nothing is left, which is the contract every real channel keeps.
    /// A codec's receive loop ends on that 0, so getting it wrong would hang every test that uses this. A chunk
    /// larger than <paramref name="buffer"/> is delivered across as many reads as it takes, as a stream delivers
    /// it — never truncated.
    /// </remarks>
    public async ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        if (_remainder.IsEmpty)
        {
            try
            {
                _remainder = await _inbound.Reader.ReadAsync(ct).ConfigureAwait(false);
            }
            catch (ChannelClosedException)
            {
                return 0;
            }
        }

        int n = Math.Min(_remainder.Length, buffer.Length);
        _remainder[..n].CopyTo(buffer);
        _remainder = _remainder[n..];
        return n;
    }

    /// <inheritdoc/>
    public ValueTask DisposeAsync()
    {
        IsConnected = false;
        _outbound.Writer.TryComplete(); // the peer's receive loop sees EOF, as it would on a closed socket
        return ValueTask.CompletedTask;
    }

    #endregion
}
