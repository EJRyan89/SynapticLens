using SynapticLens.Hl7.Core.Models;
using SynapticLens.Hl7.Receiver.Sinks;

namespace SynapticLens.Hl7.Receiver.Tests;

/// <summary>
/// A promoted capture numbers its messages by position, like every other source in the library.
/// </summary>
/// <remarks>
/// The third producer of that invariant, and the only one that does not get it from the parser. A received
/// message's <c>Index</c> is a running receive counter, so it is whatever the receiver had seen at the time —
/// <c>Snapshot</c> re-indexes precisely so a promoted capture behaves like an imported file downstream. The
/// consumers are positional (<c>GET /api/templates/{id}/messages/{index}</c>) and the Validator's device view
/// follows <c>DeviceTimeline.MessageIndices</c> into them, so a capture that kept its receive counters would
/// send a click to the wrong message rather than to an error.
/// </remarks>
public class CaptureBufferIndexTests
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    private static ParsedMessage Received(int receiveCounter, string controlId)
        => new(
            receiveCounter,
            $"MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A01|{controlId}|P|2.5",
            new Dictionary<string, List<string[]>>(),
            "ADT^A01",
            DateTimeOffset.UnixEpoch,
            null,
            null,
            0);

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// Receive counters that do not start at zero and skip a value still snapshot as 0, 1, 2.
    /// </summary>
    [Fact]
    public async Task ASnapshotNumbersCapturedMessagesFromZeroRegardlessOfTheirReceiveCounters()
    {
        await using CaptureBufferSink sink = new();
        await sink.OnMessageAsync(Received(7, "MSG7"), []);
        await sink.OnMessageAsync(Received(9, "MSG9"), []);
        await sink.OnMessageAsync(Received(10, "MSG10"), []);

        IReadOnlyList<ParsedMessage> snapshot = sink.Snapshot().Messages;

        Assert.Equal([0, 1, 2], snapshot.Select(m => m.Index));
    }

    /// <summary>
    /// And re-indexing must not reorder: position i is still the i-th message received.
    /// </summary>
    [Fact]
    public async Task ReIndexingPreservesTheOrderMessagesArrivedIn()
    {
        await using CaptureBufferSink sink = new();
        await sink.OnMessageAsync(Received(7, "MSG7"), []);
        await sink.OnMessageAsync(Received(9, "MSG9"), []);
        await sink.OnMessageAsync(Received(10, "MSG10"), []);

        IReadOnlyList<ParsedMessage> snapshot = sink.Snapshot().Messages;

        Assert.Contains("MSG7", snapshot[0].Raw, StringComparison.Ordinal);
        Assert.Contains("MSG9", snapshot[1].Raw, StringComparison.Ordinal);
        Assert.Contains("MSG10", snapshot[2].Raw, StringComparison.Ordinal);
    }

    #endregion
}
