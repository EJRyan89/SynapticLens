using SynapticLens.Core.Net;

namespace SynapticLens.Hl7.Core.Codecs;

/// <summary>
/// The send/receive exchange shared by the codecs that do no framing of their own.
/// </summary>
/// <remarks>
/// <see cref="RawCodec"/> and <see cref="DatagramCodec"/> read one message per inbound chunk — the first because
/// it deliberately adds no framing, the second because a datagram already is the boundary. That makes their
/// egress and ingress the same algorithm, and they held byte-identical copies of it differing only in three
/// constants.
/// <para>
/// Deliberately a helper rather than a base class. The two remain separate public types with their own defaults
/// and their own documentation, so a reader still meets "UDP: 64 KB buffer, 500 ms, acks optional" and "raw TCP:
/// 8 KB, 10 s, always acks" as distinct things — inheritance would have hidden exactly the parameters that make
/// them different.
/// </para>
/// <para>
/// Not shared with <see cref="MllpCodec"/>, whose reads cannot be one-chunk-one-message: an MLLP frame may span
/// chunk boundaries, which is a genuinely different algorithm rather than the same one with other constants.
/// </para>
/// </remarks>
internal static class UnframedExchange
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// Send a payload, then treat the next inbound chunk as its acknowledgement.
    /// </summary>
    /// <param name="channel">The channel to exchange over.</param>
    /// <param name="payload">The bytes to send.</param>
    /// <param name="bufferBytes">Size of the read buffer — one chunk is one message, so this bounds a message.</param>
    /// <param name="ackTimeoutMs">How long to wait for the reply before reporting <see cref="SendResult.NoAck"/>.</param>
    /// <param name="emptyReadIsClose">
    /// Whether a zero-byte read is the peer closing the connection, which fails the send as
    /// <see cref="TransportFailureKinds.PeerClosed"/>. True over TCP, where it is exactly that. False over UDP, which
    /// has no connection to close: there it is an empty datagram or a channel that has stopped, and reads as
    /// <see cref="SendResult.NoAck"/>.
    /// </param>
    /// <param name="ct">Cancellation for the whole exchange.</param>
    internal static async Task<SendResult> SendAndAwaitAckAsync(
        ITransportChannel channel, byte[] payload, int bufferBytes, int ackTimeoutMs, bool emptyReadIsClose,
        CancellationToken ct)
    {
        await channel.SendAsync(payload, ct).ConfigureAwait(false);
        using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(ackTimeoutMs);
        byte[] temp = new byte[bufferBytes];
        try
        {
            int n = await channel.ReceiveAsync(temp, timeoutCts.Token).ConfigureAwait(false);
            if (n == 0)
            {
                return emptyReadIsClose ? throw TransportFailures.PeerClosed(channel.RemoteDescription) : SendResult.NoAck;
            }

            byte[] response = temp[..n];
            return new SendResult(AckParser.Parse(response), response);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // The timeout elapsed rather than the caller cancelling: best-effort, so an absent reply is NoAck
            // rather than an error. A caller-driven cancel is left to propagate.
            return SendResult.NoAck;
        }
    }

    /// <summary>
    /// Read messages until the channel closes or the token trips, one per inbound chunk.
    /// </summary>
    /// <param name="channel">The channel to read from.</param>
    /// <param name="onMessage">Handler for each message; returns ACK bytes, or null to send nothing.</param>
    /// <param name="bufferBytes">Size of the read buffer — one chunk is one message, so this bounds a message.</param>
    /// <param name="sendAcks">Whether an ACK returned by <paramref name="onMessage"/> is actually sent back.</param>
    /// <param name="ct">Cancellation for the loop.</param>
    internal static async Task ReceiveLoopAsync(
        ITransportChannel channel,
        Func<byte[], CancellationToken, Task<byte[]?>> onMessage,
        int bufferBytes,
        bool sendAcks,
        CancellationToken ct)
    {
        byte[] temp = new byte[bufferBytes];
        while (!ct.IsCancellationRequested)
        {
            int n = await channel.ReceiveAsync(temp, ct).ConfigureAwait(false);
            if (n == 0)
            {
                break;
            }

            byte[]? ack = await onMessage(temp[..n], ct).ConfigureAwait(false);
            if (sendAcks && ack is not null)
            {
                await channel.SendAsync(ack, ct).ConfigureAwait(false);
            }
        }
    }

    #endregion

    #region Public Interface

    #endregion
}
