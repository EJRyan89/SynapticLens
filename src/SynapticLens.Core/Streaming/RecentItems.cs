namespace SynapticLens.Core.Streaming;

/// <summary>
/// The newest items a live instance produced, kept so that a view which was not listening when they were announced
/// can read them back.
/// </summary>
/// <remarks>
/// <b>Why it exists.</b> Live events are pushed once and not replayed, so anything pushed before a view's connection
/// came up — or while it was down — never reaches it. Each instance therefore keeps what it announced, and the view
/// re-reads it on every transition to connected. Both directions keep one (a stream its sends, a receiver what it
/// received), which is why this lives in Core rather than in either of them.
/// <para>
/// <b>Bounded, newest kept</b>, for the reason a receiver's capture is: an instance runs for hours under a soak.
/// Held on the instance rather than beside it, so it goes when the instance does.
/// </para>
/// </remarks>
/// <typeparam name="T">What is kept: one announcement, as the event carried it.</typeparam>
public sealed class RecentItems<T>
{
    #region Non-Public Data Members

    private readonly Queue<T> _items = new();
    private readonly Lock _lock = new();

    #endregion

    #region Public Interface

    /// <summary>
    /// How many items are kept unless the owner says otherwise — the renderer's default feed retention, so a
    /// backfill is neither trimmed on arrival nor shorter than the feed it restores.
    /// </summary>
    public const int DefaultCapacity = 1000;

    /// <param name="capacity">The most items kept at once; at least one.</param>
    public RecentItems(int capacity = DefaultCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        Capacity = capacity;
    }

    /// <summary>
    /// The most items kept at once.
    /// </summary>
    public int Capacity { get; }

    /// <summary>
    /// Keeps <paramref name="item"/>, letting the oldest go when full.
    /// </summary>
    public void Add(T item)
    {
        lock (_lock)
        {
            if (_items.Count == Capacity)
            {
                _items.Dequeue();
            }

            _items.Enqueue(item);
        }
    }

    /// <summary>
    /// A copy of what is kept, oldest first.
    /// </summary>
    public IReadOnlyList<T> Snapshot()
    {
        lock (_lock)
        {
            return [.. _items];
        }
    }

    #endregion
}
