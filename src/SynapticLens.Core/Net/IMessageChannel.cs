namespace SynapticLens.Core.Net;

/// <summary>
/// Acknowledgment outcome of an egress send.
/// </summary>
public enum AckCode
{
    /// <summary>
    /// Application Accept.
    /// </summary>
    AA,

    /// <summary>
    /// Application Error.
    /// </summary>
    AE,

    /// <summary>
    /// Application Reject.
    /// </summary>
    AR,

    /// <summary>
    /// No acknowledgment received (e.g. UDP best-effort, or transport with ACK disabled).
    /// </summary>
    NoAck
}

/// <summary>
/// Result of sending one message: the ACK outcome plus the raw response bytes (if any).
/// </summary>
public sealed record SendResult(AckCode Code, byte[]? RawResponse)
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    public static readonly SendResult NoAck = new(AckCode.NoAck, null);

    #endregion
}

/// <summary>
/// Egress abstraction the <see cref="Timing.ScheduleExecutor"/> depends on: send one fully-formed
/// application payload and return its ACK outcome. Implemented per-transport by Hl7.Core codecs
/// (MLLP over TCP, datagram over UDP, body/response over HTTP).
/// </summary>
public interface IMessageChannel : IAsyncDisposable
{
    #region Public Interface

    /// <summary>
    /// Sends one fully-formed application payload and returns its ACK outcome.
    /// </summary>
    Task<SendResult> SendAsync(byte[] payload, CancellationToken ct = default);

    #endregion
}
