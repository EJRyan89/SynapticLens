using SynapticLens.Core.Net;

namespace SynapticLens.Hl7.Core.Codecs;

/// <summary>
/// MLLP codec for TCP: frames each message with start block 0x0B and end block 0x1C 0x0D.
/// Ingress reassembles frames across reads with an <see cref="MllpFrameReader"/>, so a message split over
/// multiple TCP segments arrives whole and a frame cut off by a fresh start block is dropped.
/// </summary>
public sealed class MllpCodec : IHl7Codec
{
    #region Non-Public Data Members

    private const byte Start = 0x0B;
    private const byte End1 = 0x1C;
    private const byte End2 = 0x0D;

    #endregion

    #region Non-Public Properties/Methods

    private async Task<byte[]?> ReadOneAsync(ITransportChannel channel, CancellationToken ct)
    {
        using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(AckTimeoutMs);
        MllpFrameReader reader = new(MaxFrameBytes);
        byte[] temp = new byte[4096];
        try
        {
            while (true)
            {
                int n = await channel.ReceiveAsync(temp, timeoutCts.Token).ConfigureAwait(false);
                if (n == 0)
                {
                    // The peer closed, before its acknowledgement or part-way through it. Not NoAck: that would
                    // report the message sent to a peer that is gone, and leave the stream running until a later
                    // write happened to fail.
                    throw TransportFailures.PeerClosed(channel.RemoteDescription);
                }

                reader.Append(temp.AsSpan(0, n));
                if (reader.TryRead(out byte[] msg))
                {
                    return msg;
                }
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null; // ACK timeout
        }
        catch (InvalidDataException)
        {
            return null; // a reply too large to be an acknowledgement is not one
        }
    }

    #endregion

    #region Public Interface

    /// <summary>
    /// Max time to wait for an ACK on egress before returning NoAck.
    /// </summary>
    public int AckTimeoutMs { get; init; } = 10_000;

    /// <summary>
    /// The largest payload one inbound frame may carry; a larger one ends the connection on ingress and reads as
    /// NoAck on egress. See <see cref="MllpFrameReader"/>.
    /// </summary>
    public int MaxFrameBytes { get; init; } = MllpFrameReader.DefaultMaxFrameBytes;

    public static byte[] Frame(ReadOnlySpan<byte> payload)
    {
        byte[] framed = new byte[payload.Length + 3];
        framed[0] = Start;
        payload.CopyTo(framed.AsSpan(1));
        framed[^2] = End1;
        framed[^1] = End2;
        return framed;
    }

    /// <inheritdoc/>
    public async Task<SendResult> SendAsync(ITransportChannel channel, byte[] payload, CancellationToken ct = default)
    {
        await channel.SendAsync(Frame(payload), ct).ConfigureAwait(false);
        byte[]? response = await ReadOneAsync(channel, ct).ConfigureAwait(false);
        return response is null ? SendResult.NoAck : new SendResult(AckParser.Parse(response), response);
    }

    /// <inheritdoc/>
    public async Task ReceiveLoopAsync(ITransportChannel channel, Func<byte[], CancellationToken, Task<byte[]?>> onMessage, CancellationToken ct = default)
    {
        MllpFrameReader reader = new(MaxFrameBytes);
        byte[] temp = new byte[4096];
        while (!ct.IsCancellationRequested)
        {
            int n = await channel.ReceiveAsync(temp, ct).ConfigureAwait(false);
            if (n == 0)
            {
                break; // peer closed
            }

            reader.Append(temp.AsSpan(0, n));
            while (reader.TryRead(out byte[] msg))
            {
                byte[]? ack = await onMessage(msg, ct).ConfigureAwait(false);
                if (ack is not null)
                {
                    await channel.SendAsync(Frame(ack), ct).ConfigureAwait(false);
                }
            }
        }
    }

    #endregion
}
