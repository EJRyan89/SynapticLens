using NSubstitute;
using SynapticLens.Core.Net;

namespace SynapticLens.Core.Tests.Common;

/// <summary>
/// Builders for test-double substitutes (NSubstitute).
/// </summary>
internal static class Substitutes
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// An <see cref="IMessageChannel"/> substitute that records each sent payload and its send time and
    /// returns a fixed ACK. Timestamps are captured in the callback because NSubstitute doesn't record
    /// call times; the send list is locked so concurrent senders (StreamCoordinator) stay consistent.
    /// </summary>
    /// <param name="ack">The acknowledgement every send returns.</param>
    /// <param name="onSend">
    /// Invoked with the number of sends so far, from inside the send itself. A test that must act at a precise
    /// point in a run acts here rather than sleeping for one: the callback runs between two slots by
    /// construction, where a sleep only lands between them if the machine cooperates.
    /// </param>
    public static (IMessageChannel Channel, List<byte[]> Sends, List<DateTimeOffset> SendTimes) RecordingChannel(
        AckCode ack = AckCode.AA, Action<int>? onSend = null)
    {
        List<byte[]> sends = [];
        List<DateTimeOffset> sendTimes = [];
        IMessageChannel channel = Substitute.For<IMessageChannel>();
        channel
            .SendAsync(
                Arg.Do<byte[]>(payload =>
                {
                    int count;
                    lock (sends)
                    {
                        sends.Add(payload);
                        sendTimes.Add(DateTimeOffset.UtcNow);
                        count = sends.Count;
                    }

                    onSend?.Invoke(count);
                }),
                Arg.Any<CancellationToken>())
            .Returns(new SendResult(ack, null));
        return (channel, sends, sendTimes);
    }

    #endregion
}
