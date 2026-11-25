using SynapticLens.Core.Net;

namespace SynapticLens.TestSupport;

/// <summary>
/// In-memory <see cref="ITransportChannel"/>: hands back queued inbound chunks and records everything sent.
/// </summary>
/// <remarks>
/// Three of these grew independently before this one — one recording, one recording-with-blocking, and one inert
/// — and they were the same class. This is their union: construct it with no chunks for a channel that reads
/// EOF immediately, with chunks to script a conversation, and with <see cref="BlockWhenDrained"/> to hold the
/// receive open once they run out.
/// <para>
/// Hand-written rather than an NSubstitute substitute, which is the standing exception recorded in the coding
/// guidelines: arranging the <c>ValueTask&lt;int&gt;</c> <c>ReceiveAsync</c> through the fluent API trips the
/// gated CA2012/VSTHRD110 analyzers, and in-source suppressions are banned.
/// </para>
/// </remarks>
public sealed class ScriptedChannel : ITransportChannel
{
    #region Non-Public Data Members

    private readonly Queue<byte[]> _inbound;

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// Creates a channel that returns the given chunks from <see cref="ReceiveAsync"/>, in order.
    /// </summary>
    /// <param name="inbound">
    /// The chunks to hand back, one per receive. Pass none for a channel that reports EOF at once.
    /// </param>
    public ScriptedChannel(params byte[][] inbound)
        => _inbound = new Queue<byte[]>(inbound);

    /// <summary>
    /// When the inbound queue is empty, block until cancelled instead of returning 0 (EOF).
    /// </summary>
    public bool BlockWhenDrained { get; init; }

    /// <summary>
    /// Every payload passed to <see cref="SendAsync"/>, in order.
    /// </summary>
    public List<byte[]> Sent { get; } = [];

    /// <inheritdoc/>
    public bool IsConnected
        => true;

    /// <inheritdoc/>
    public string RemoteDescription
        => "in-memory";

    /// <inheritdoc/>
    public ValueTask SendAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
    {
        Sent.Add(data.ToArray());
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public async ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        if (_inbound.Count > 0)
        {
            byte[] next = _inbound.Dequeue();
            next.CopyTo(buffer);
            return next.Length;
        }

        if (BlockWhenDrained)
        {
            await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
        }

        return 0;
    }

    /// <inheritdoc/>
    public ValueTask DisposeAsync()
        => ValueTask.CompletedTask;

    #endregion
}
