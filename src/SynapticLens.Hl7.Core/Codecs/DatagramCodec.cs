using SynapticLens.Core.Net;

namespace SynapticLens.Hl7.Core.Codecs;

/// <summary>
/// UDP codec: one datagram = one message. Egress ACK is best-effort — if no reply datagram arrives
/// within the timeout, the result is NoAck.
/// </summary>
public sealed class DatagramCodec : IHl7Codec
{
    #region Non-Public Data Members

    /// <summary>
    /// A datagram's maximum payload, so one read always takes a whole message.
    /// </summary>
    private const int BufferBytes = 65536;

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// How long to wait for a reply datagram before treating the send as un-acked.
    /// </summary>
    public int AckTimeoutMs { get; init; } = 500;

    /// <summary>
    /// Whether the ingress side replies with an ACK datagram.
    /// </summary>
    public bool SendAcks { get; init; } = true;

    /// <inheritdoc/>
    public Task<SendResult> SendAsync(ITransportChannel channel, byte[] payload, CancellationToken ct = default)
        => UnframedExchange.SendAndAwaitAckAsync(channel, payload, BufferBytes, AckTimeoutMs, emptyReadIsClose: false, ct);

    /// <inheritdoc/>
    public Task ReceiveLoopAsync(ITransportChannel channel, Func<byte[], CancellationToken, Task<byte[]?>> onMessage, CancellationToken ct = default)
        => UnframedExchange.ReceiveLoopAsync(channel, onMessage, BufferBytes, SendAcks, ct);

    #endregion
}
