using SynapticLens.Core.Streaming;

namespace SynapticLens.Core.Tests;

/// <summary>
/// The bounded record a live instance keeps of what it last sent or received, so a feed that was not listening can
/// read it back.
/// </summary>
public class RecentItemsTests
{
    #region Test Methods

    [Fact]
    public void ItemsAreReadBackOldestFirst()
    {
        RecentItems<int> recent = new(capacity: 3);
        recent.Add(1);
        recent.Add(2);

        Assert.Equal([1, 2], recent.Snapshot());
    }

    /// <summary>
    /// Past its capacity the oldest goes, so a soak running for hours holds the newest and no more.
    /// </summary>
    [Fact]
    public void PastItsCapacityTheOldestGo()
    {
        RecentItems<int> recent = new(capacity: 3);
        foreach (int i in new[] { 1, 2, 3, 4, 5 })
        {
            recent.Add(i);
        }

        Assert.Equal([3, 4, 5], recent.Snapshot());
    }

    /// <summary>
    /// A snapshot is a copy: what is added after it was taken does not change it under the reader.
    /// </summary>
    [Fact]
    public void ASnapshotIsUnaffectedByLaterAdds()
    {
        RecentItems<int> recent = new(capacity: 2);
        recent.Add(1);
        IReadOnlyList<int> before = recent.Snapshot();

        recent.Add(2);
        recent.Add(3);

        Assert.Equal([1], before);
    }

    [Fact]
    public void ACapacityBelowOneIsRefused()
        => Assert.Throws<ArgumentOutOfRangeException>(() => new RecentItems<int>(capacity: 0));

    /// <summary>
    /// The default is 1000 because that is what the renderer's feed keeps by default: a backfill of more would be
    /// trimmed on arrival, and of fewer would leave a feed shorter after a reconnect than before it.
    /// </summary>
    [Fact]
    public void TheDefaultCapacityIsTheFeedsDefaultRetention()
        => Assert.Equal(1000, RecentItems<int>.DefaultCapacity);

    /// <summary>
    /// A sender and a reader on different threads: every add lands, and no snapshot is torn.
    /// </summary>
    [Fact]
    public async Task ConcurrentAddsAreAllKept()
    {
        RecentItems<int> recent = new(capacity: 10_000);

        await Task.WhenAll(Enumerable.Range(0, 4).Select(t => Task.Run(() =>
        {
            for (int i = 0; i < 1000; i++)
            {
                recent.Add(t);
                _ = recent.Snapshot();
            }
        })));

        Assert.Equal(4000, recent.Snapshot().Count);
    }

    #endregion
}
