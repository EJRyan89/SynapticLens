using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;

namespace SynapticLens.Soak;

/// <summary>
/// A hub subscriber, as the renderer is one: it counts the live-feed batches the Api pushes and, when it is the
/// fast one, keeps every send's instant for the jitter figures.
/// </summary>
/// <remarks>
/// A <em>slow</em> observer stalls in its handler. The client runs handlers one at a time on its receive loop, so
/// a stalled handler stops it reading the socket — which is what a renderer busy rendering does — and the Api's
/// side of that connection is left holding whatever it has not yet been able to write.
/// </remarks>
internal sealed class FeedObserver : IAsyncDisposable
{
    #region Non-Public Data Members

    private readonly HubConnection _connection;
    private readonly TimeSpan _stall;
    private readonly ConcurrentDictionary<string, ConcurrentBag<DateTimeOffset>> _sends = new();
    private readonly ConcurrentDictionary<string, long> _ackCodes = new();
    private long _sentItems;
    private long _receivedItems;
    private long _batches;
    private long _droppedItems;

    #endregion

    #region Non-Public Properties/Methods

    private async Task OnSentAsync(JsonElement payload)
    {
        Interlocked.Increment(ref _batches);
        CountDropped(payload);
        string streamId = payload.GetProperty("streamId").GetString()!;
        foreach (JsonElement item in payload.GetProperty("items").EnumerateArray())
        {
            Interlocked.Increment(ref _sentItems);
            if (_stall == TimeSpan.Zero)
            {
                _sends.GetOrAdd(streamId, _ => []).Add(item.GetProperty("sentAtUtc").GetDateTimeOffset());
                _ackCodes.AddOrUpdate(item.GetProperty("ack").GetString()!, 1, (_, n) => n + 1);
            }
        }

        await StallAsync().ConfigureAwait(false);
    }

    private async Task OnReceivedAsync(JsonElement payload)
    {
        Interlocked.Increment(ref _batches);
        CountDropped(payload);
        Interlocked.Add(ref _receivedItems, payload.GetProperty("items").GetArrayLength());
        await StallAsync().ConfigureAwait(false);
    }

    private void CountDropped(JsonElement payload)
    {
        if (payload.TryGetProperty("dropped", out JsonElement dropped) && dropped.ValueKind == JsonValueKind.Number)
        {
            Interlocked.Add(ref _droppedItems, dropped.GetInt64());
        }
    }

    private Task StallAsync()
        => _stall == TimeSpan.Zero ? Task.CompletedTask : Task.Delay(_stall);

    private FeedObserver(HubConnection connection, TimeSpan stall)
    {
        _connection = connection;
        _stall = stall;
        _connection.On<JsonElement>("MessagesSent", OnSentAsync);
        _connection.On<JsonElement>("MessagesReceived", OnReceivedAsync);
    }

    #endregion

    #region Public Interface

    /// <summary>
    /// Connects to the Api's hub. A non-zero <paramref name="stall"/> makes a slow observer, which keeps no send
    /// instants — its job is to lag, not to measure.
    /// </summary>
    public static async Task<FeedObserver> ConnectAsync(string baseAddress, string token, TimeSpan stall, CancellationToken ct)
    {
        HubConnection connection = new HubConnectionBuilder()
            .WithUrl($"{baseAddress}/hubs/toolbox", o => o.AccessTokenProvider = () => Task.FromResult<string?>(token))
            .Build();
        FeedObserver observer = new(connection, stall);
        await connection.StartAsync(ct).ConfigureAwait(false);
        return observer;
    }

    public long SentItems => Interlocked.Read(ref _sentItems);

    public long ReceivedItems => Interlocked.Read(ref _receivedItems);

    public long Batches => Interlocked.Read(ref _batches);

    /// <summary>
    /// Items the Api reported it dropped rather than queue for this subscriber.
    /// </summary>
    public long DroppedItems => Interlocked.Read(ref _droppedItems);

    /// <summary>
    /// Whether the hub connection is still up — a stalled subscriber the Api has dropped reads "Disconnected".
    /// </summary>
    public string ConnectionState => _connection.State.ToString();

    /// <summary>
    /// Every send instant seen, per stream.
    /// </summary>
    public IReadOnlyDictionary<string, DateTimeOffset[]> SendsByStream
        => _sends.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray());

    /// <summary>
    /// How many sends came back with each acknowledgement code.
    /// </summary>
    public IReadOnlyDictionary<string, long> AckCodes
        => _ackCodes.ToDictionary(kv => kv.Key, kv => kv.Value);

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
        => await _connection.DisposeAsync().ConfigureAwait(false);

    #endregion
}
