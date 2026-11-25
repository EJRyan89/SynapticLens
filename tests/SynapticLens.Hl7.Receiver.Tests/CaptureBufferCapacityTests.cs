using SynapticLens.Hl7.Core.Models;
using SynapticLens.Hl7.Receiver.Sinks;

namespace SynapticLens.Hl7.Receiver.Tests;

/// <summary>
/// The in-memory capture holds the newest messages up to its capacity and counts what it let go, so a receiver
/// left running for a soak holds a bounded amount — and a promote can say how much of the run it no longer has.
/// </summary>
public class CaptureBufferCapacityTests
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    private static ParsedMessage Received(int counter)
        => new(
            counter,
            $"MSH|^~\\&|App|Fac|R|RF|20240101120000||ADT^A01|MSG{counter}|P|2.5",
            new Dictionary<string, List<string[]>>(),
            "ADT^A01",
            DateTimeOffset.UnixEpoch,
            null,
            null,
            0);

    private static async Task<CaptureBufferSink> FilledAsync(int capacity, int messages)
    {
        CaptureBufferSink sink = new(capacity);
        for (int i = 0; i < messages; i++)
        {
            await sink.OnMessageAsync(Received(i), []);
        }

        return sink;
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public async Task UnderItsCapacityTheCaptureHoldsEverythingAndDropsNothing()
    {
        await using CaptureBufferSink sink = await FilledAsync(capacity: 5, messages: 3);

        CaptureSnapshot snapshot = sink.Snapshot();

        Assert.Equal(3, snapshot.Messages.Count);
        Assert.Equal(0, snapshot.Dropped);
    }

    [Fact]
    public async Task PastItsCapacityTheOldestGoFirstAndAreCounted()
    {
        await using CaptureBufferSink sink = await FilledAsync(capacity: 3, messages: 5);

        CaptureSnapshot snapshot = sink.Snapshot();

        // MSG0 and MSG1 are gone; what is held is the newest three, in the order they arrived.
        Assert.Equal(["MSG2", "MSG3", "MSG4"], snapshot.Messages.Select(m => m.Raw.Split('|')[9]));
        Assert.Equal(2, snapshot.Dropped);
        Assert.Equal(3, sink.Count);
        Assert.Equal(2, sink.Dropped);
    }

    [Fact]
    public async Task WhatIsHeldIsNumberedFromZeroLikeAnyOtherSource()
    {
        await using CaptureBufferSink sink = await FilledAsync(capacity: 2, messages: 4);

        Assert.Equal([0, 1], sink.Snapshot().Messages.Select(m => m.Index));
    }

    [Fact]
    public async Task ACapacityOfOneHoldsTheLatestMessage()
    {
        await using CaptureBufferSink sink = await FilledAsync(capacity: 1, messages: 3);

        CaptureSnapshot snapshot = sink.Snapshot();

        Assert.Contains("MSG2", Assert.Single(snapshot.Messages).Raw, StringComparison.Ordinal);
        Assert.Equal(2, snapshot.Dropped);
    }

    [Fact]
    public void AReceiverHoldsFiftyThousandMessagesUnlessToldOtherwise()
    {
        // Pinned as a literal: at the ~3.5 KB a generated PCD-01 costs held, about 175 MB per receiver.
        Assert.Equal(50_000, new CaptureBufferSink().Capacity);
        Assert.Equal(50_000, new Models.ReceiverOptions { Transport = new() }.CaptureCapacity);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ACapacityBelowOneIsRefused(int capacity)
        => Assert.Throws<ArgumentOutOfRangeException>(() => new CaptureBufferSink(capacity));

    #endregion
}
