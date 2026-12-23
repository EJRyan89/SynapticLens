using Microsoft.AspNetCore.SignalR;
using SynapticLens.Api.Endpoints;
using SynapticLens.Api.Hubs;
using SynapticLens.Hl7.Receiver;
using SynapticLens.Hl7.Receiver.Models;
using SynapticLens.Hl7.Simulator;
using SynapticLens.Hl7.Simulator.Models;

namespace SynapticLens.Api.Realtime;

/// <summary>
/// Subscribes to Simulator/Receiver events and pushes them to SignalR clients. Live message feeds are
/// coalesced into ~100ms batches to avoid flooding the UI on high-frequency streams. Every payload
/// carries workspaceId so each tab consumes only its own events.
/// </summary>
/// <remarks>
/// A feed item is the named <see cref="SentFeedItem"/> or <see cref="ReceivedFeedItem"/> that
/// <c>GET /api/streams/feed</c> and <c>GET /api/receivers/feed</c> also answer with, so a row pushed here and the
/// same row read back after a reconnect are one shape. The hub serializes with the REST options (see
/// <see cref="WireJson"/>) for the same reason.
/// </remarks>
public sealed class EventRelay : IDisposable
{
    #region Non-Public Data Members

    private readonly IHubContext<ToolboxHub> _hub;
    private readonly Lock _lock = new();
    private readonly Dictionary<(Guid Ws, string Id), List<SentFeedItem>> _sent = [];
    private readonly Dictionary<(Guid Ws, string Id), List<ReceivedFeedItem>> _received = [];
    private readonly Timer _flushTimer;

    #endregion

    #region Non-Public Properties/Methods

    private void OnSent(StreamInstance inst, SentMessage m)
    {
        SentFeedItem item = SentFeedItem.From(m);
        lock (_lock)
        {
            (Guid WorkspaceId, string StreamId) key = (inst.WorkspaceId, inst.StreamId);
            if (!_sent.TryGetValue(key, out List<SentFeedItem>? list))
            {
                _sent[key] = list = [];
            }

            list.Add(item);
        }
    }

    private void OnReceived(ReceiverEndpoint ep, ReceivedNotification n)
    {
        ReceivedFeedItem item = ReceivedFeedItem.From(n);
        lock (_lock)
        {
            (Guid WorkspaceId, string ReceiverId) key = (ep.WorkspaceId, ep.ReceiverId);
            if (!_received.TryGetValue(key, out List<ReceivedFeedItem>? list))
            {
                _received[key] = list = [];
            }

            list.Add(item);
        }
    }

    private void Flush()
    {
        List<(Guid Ws, string Id, List<SentFeedItem> Items)> sentBatches;
        List<(Guid Ws, string Id, List<ReceivedFeedItem> Items)> recvBatches;
        lock (_lock)
        {
            sentBatches = [.. _sent.Select(kv => (kv.Key.Ws, kv.Key.Id, kv.Value))];
            recvBatches = [.. _received.Select(kv => (kv.Key.Ws, kv.Key.Id, kv.Value))];
            _sent.Clear();
            _received.Clear();
        }

        foreach ((Guid workspaceId, string id, List<SentFeedItem> items) in sentBatches)
        {
            Push("MessagesSent", new { workspaceId, streamId = id, items });
        }

        foreach ((Guid workspaceId, string id, List<ReceivedFeedItem> items) in recvBatches)
        {
            Push("MessagesReceived", new { workspaceId, receiverId = id, items });
        }
    }

    private void Push(string method, object payload)
        => _ = _hub.Clients.All.SendAsync(method, payload);

    #endregion

    #region Public Interface

    /// <summary>
    /// Subscribes to Simulator, Receiver and source-library events and starts the ~100ms flush timer that batches
    /// the live feeds out to SignalR clients.
    /// </summary>
    public EventRelay(
        IHubContext<ToolboxHub> hub, StreamManager simulator, ReceiverManager receiver, ImportRegistry sources)
    {
        _hub = hub;

        // The one event with no workspaceId, because the library is app-global: every open tab's Sources list is a
        // copy of it. A workspace id here would make the renderer's per-tab filter drop it everywhere but one tab.
        sources.Changed += () => Push("SourcesChanged", new { });

        // Neither StreamError nor ReceiverStatus carries a failure's reason. It is held on the descriptor, named, and
        // the renderer re-reads the listing on either event; a copy here could only be the English sentence.
        simulator.MessageSent += OnSent;
        simulator.StreamCompleted += i => Push("StreamComplete", new { workspaceId = i.WorkspaceId, streamId = i.StreamId });
        simulator.StreamErrored += (i, _) => Push("StreamError", new { workspaceId = i.WorkspaceId, streamId = i.StreamId });
        simulator.StreamListening += i => Push("StreamListening", new { workspaceId = i.WorkspaceId, streamId = i.StreamId, boundPort = i.BoundPort });

        receiver.MessageReceived += OnReceived;
        receiver.StatusChanged += ep => Push("ReceiverStatus", new
        {
            workspaceId = ep.WorkspaceId,
            receiverId = ep.ReceiverId,
            state = ep.Status.ToString(),
            activeConnections = ep.ActiveConnections,
            messagesReceived = ep.MessagesReceived,
            // A capture that has stopped, full or failed, shows nowhere else: the receiver goes on receiving and
            // acknowledging perfectly, so every other field here still reads healthy.
            capture = ep.FileCapture.ToString()
        });

        _flushTimer = new Timer(_ => Flush(), null, 100, 100);
    }

    /// <inheritdoc/>
    public void Dispose()
        => _flushTimer.Dispose();

    #endregion
}
