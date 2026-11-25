using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Receiver.Sinks;

/// <summary>
/// What a capture holds at one moment, and how many earlier messages it has already let go.
/// </summary>
/// <param name="Messages">The held messages, oldest first, numbered from zero.</param>
/// <param name="Dropped">How many messages arrived before the oldest one held and are no longer in memory.</param>
public sealed record CaptureSnapshot(IReadOnlyList<ParsedMessage> Messages, long Dropped);

/// <summary>
/// Keeps the newest received messages in memory for analysis and promotion to the source library.
/// </summary>
/// <remarks>
/// <b>Bounded, newest kept.</b> A receiver is left running for hours under a soak, and every message it holds is
/// a parsed message with its segment dictionary, so an unbounded capture grows until the process does not fit.
/// Past <see cref="Capacity"/> the oldest message goes and is counted in <see cref="Dropped"/>; the rotating file
/// capture, when one is configured, is the complete record. Newest rather than oldest, because what an operator
/// promotes in the middle of a run is almost always what just happened.
/// </remarks>
public sealed class CaptureBufferSink : ISink
{
    #region Non-Public Data Members

    private readonly Queue<ParsedMessage> _messages = new();
    private readonly Lock _lock = new();
    private long _dropped;

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// How many messages a capture holds unless its receiver says otherwise.
    /// </summary>
    public const int DefaultCapacity = 50_000;

    /// <param name="capacity">The most messages held at once; at least one.</param>
    public CaptureBufferSink(int capacity = DefaultCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        Capacity = capacity;
    }

    /// <summary>
    /// The most messages held at once.
    /// </summary>
    public int Capacity { get; }

    /// <inheritdoc/>
    public Task OnMessageAsync(ParsedMessage parsed, byte[] raw, CancellationToken ct = default)
    {
        lock (_lock)
        {
            if (_messages.Count == Capacity)
            {
                _messages.Dequeue();
                _dropped++;
            }

            _messages.Enqueue(parsed);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// How many messages are held.
    /// </summary>
    public int Count { get { lock (_lock) { return _messages.Count; } } }

    /// <summary>
    /// How many messages have been let go to stay within <see cref="Capacity"/>.
    /// </summary>
    public long Dropped { get { lock (_lock) { return _dropped; } } }

    /// <summary>
    /// The held messages, re-indexed from zero, and the count let go before them — read together, so the two
    /// always describe the same moment.
    /// </summary>
    public CaptureSnapshot Snapshot()
    {
        lock (_lock)
        {
            return new CaptureSnapshot([.. _messages.Select((m, i) => m with { Index = i })], _dropped);
        }
    }

    /// <inheritdoc/>
    public ValueTask DisposeAsync()
        => ValueTask.CompletedTask;

    #endregion
}
