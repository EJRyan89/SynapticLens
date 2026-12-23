using SynapticLens.Core.Models;
using SynapticLens.Core.Net;

namespace SynapticLens.Hl7.Core.Codecs;

/// <summary>
/// Bridges HL7 messages onto a Core <see cref="ITransportChannel"/>, both directions.
/// Egress: <see cref="SendAsync"/> frames/sends one message and reads its ACK.
/// Ingress: <see cref="ReceiveLoopAsync"/> de-frames inbound messages, invoking a handler whose
/// returned bytes (an ACK) are sent back over the same channel.
/// </summary>
public interface IHl7Codec
{
    #region Public Interface

    /// <summary>
    /// Frames and sends one message over <paramref name="channel"/> and reads its ACK.
    /// </summary>
    Task<SendResult> SendAsync(ITransportChannel channel, byte[] payload, CancellationToken ct = default);

    /// <summary>
    /// De-frames inbound messages from <paramref name="channel"/>, invoking <paramref name="onMessage"/>
    /// per message; any bytes it returns (an ACK) are sent back over the same channel.
    /// </summary>
    /// <remarks>
    /// Returns normally when the peer closes the connection. That is the end of one connection, not a failure of
    /// the codec: a listener goes on accepting others, while a Client-role receiver, which had only this one,
    /// reports <c>PeerClosed</c>.
    /// </remarks>
    Task ReceiveLoopAsync(ITransportChannel channel, Func<byte[], CancellationToken, Task<byte[]?>> onMessage, CancellationToken ct = default);

    #endregion
}

/// <summary>
/// Adapts an <see cref="IHl7Codec"/> + a channel into the Core egress <see cref="IMessageChannel"/>.
/// </summary>
public sealed class CodecMessageChannel : IMessageChannel
{
    #region Non-Public Data Members

    private readonly IHl7Codec _codec;
    private readonly ITransportChannel _channel;

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    public CodecMessageChannel(IHl7Codec codec, ITransportChannel channel)
    {
        _codec = codec;
        _channel = channel;
    }

    /// <inheritdoc/>
    public Task<SendResult> SendAsync(byte[] payload, CancellationToken ct = default)
        => _codec.SendAsync(_channel, payload, ct);

    /// <inheritdoc/>
    public ValueTask DisposeAsync()
        => _channel.DisposeAsync();

    #endregion
}

/// <summary>
/// Selects the codec for a transport configuration.
/// </summary>
public static class Hl7Codecs
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    public static IHl7Codec For(TransportOptions options)
        => options.Protocol switch
        {
            Protocol.Http => new HttpCodec(),
            Protocol.Udp => new DatagramCodec(),
            _ => options.Framing == Framing.Raw ? new RawCodec() : new MllpCodec()
        };

    #endregion
}
