using System.Buffers;
using SynapticLens.Core.Net;

namespace SynapticLens.Hl7.Core.Codecs;

/// <summary>
/// HTTP codec: the message is the request body; the ACK is the response body. The Core HTTP channel
/// maps Send→POST and the following Receive→response body (egress) and request body→Receive,
/// Send→response body (ingress, one request per channel).
/// </summary>
/// <remarks>
/// A body arrives across as many reads as it takes and ends at the first read of 0, so it is read whole. The
/// codec holds no bound: the channel knows where a body ends and enforces
/// <see cref="TransportLimits.MaxMessageBytes"/> with its framework's own limit, which a byte stream such as
/// MLLP's cannot, so that codec counts instead.
/// </remarks>
public sealed class HttpCodec : IHl7Codec
{
    #region Non-Public Data Members

    private const int ReadChunkBytes = 4096;

    #endregion

    #region Non-Public Properties/Methods

    private static async Task<byte[]> ReadBodyAsync(ITransportChannel channel, CancellationToken ct)
    {
        ArrayBufferWriter<byte> body = new();
        int n;
        while ((n = await channel.ReceiveAsync(body.GetMemory(ReadChunkBytes), ct).ConfigureAwait(false)) > 0)
        {
            body.Advance(n);
        }

        return body.WrittenSpan.ToArray();
    }

    #endregion

    #region Public Interface

    /// <inheritdoc/>
    public async Task<SendResult> SendAsync(ITransportChannel channel, byte[] payload, CancellationToken ct = default)
    {
        await channel.SendAsync(payload, ct).ConfigureAwait(false); // POST body
        byte[] response = await ReadBodyAsync(channel, ct).ConfigureAwait(false); // response body = ACK
        return response.Length == 0
            ? SendResult.NoAck
            : new SendResult(AckParser.Parse(response), response);
    }

    /// <inheritdoc/>
    public async Task ReceiveLoopAsync(ITransportChannel channel, Func<byte[], CancellationToken, Task<byte[]?>> onMessage, CancellationToken ct = default)
    {
        byte[] request = await ReadBodyAsync(channel, ct).ConfigureAwait(false); // request body = one message
        if (request.Length == 0)
        {
            return;
        }

        byte[]? ack = await onMessage(request, ct).ConfigureAwait(false);
        await channel.SendAsync(ack ?? [], ct).ConfigureAwait(false); // response body = ACK
    }

    #endregion
}
