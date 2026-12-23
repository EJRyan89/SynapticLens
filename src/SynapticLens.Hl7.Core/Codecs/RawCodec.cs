using SynapticLens.Core.Net;

namespace SynapticLens.Hl7.Core.Codecs;

/// <summary>
/// Raw (unframed) codec for TCP: sends the message bytes verbatim. Egress treats the next inbound
/// chunk as the ACK; ingress treats each inbound chunk as one message.
/// </summary>
public sealed class RawCodec : IHl7Codec
{
    #region Non-Public Data Members

    /// <summary>
    /// One TCP read is one message here, so this bounds a message rather than a datagram.
    /// </summary>
    private const int BufferBytes = 8192;

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    public int AckTimeoutMs { get; init; } = 10_000;

    /// <inheritdoc/>
    public Task<SendResult> SendAsync(ITransportChannel channel, byte[] payload, CancellationToken ct = default)
        => UnframedExchange.SendAndAwaitAckAsync(channel, payload, BufferBytes, AckTimeoutMs, emptyReadIsClose: true, ct);

    /// <inheritdoc/>
    public Task ReceiveLoopAsync(ITransportChannel channel, Func<byte[], CancellationToken, Task<byte[]?>> onMessage, CancellationToken ct = default)
        // Always acks, unlike the datagram codec: a raw TCP peer is waiting on the response it asked for.
        => UnframedExchange.ReceiveLoopAsync(channel, onMessage, BufferBytes, sendAcks: true, ct);

    #endregion
}
