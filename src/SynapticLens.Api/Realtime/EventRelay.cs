using Microsoft.AspNetCore.SignalR;
using SynapticLens.Api.Hubs;
using SynapticLens.Core.Timing;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;
using SynapticLens.Hl7.Receiver;
using SynapticLens.Hl7.Simulator;
using SynapticLens.Hl7.Simulator.Models;

namespace SynapticLens.Api.Realtime;

/// <summary>
/// Subscribes to Simulator/Receiver events and pushes them to SignalR clients. Live message feeds are
/// coalesced into ~100ms batches to avoid flooding the UI on high-frequency streams. Every payload
/// carries workspaceId so each tab consumes only its own events.
/// </summary>
public sealed class EventRelay : IDisposable
{
    #region Non-Public Data Members

    private readonly IHubContext<ToolboxHub> _hub;
    private readonly Lock _lock = new();
    private readonly Dictionary<(Guid Ws, string Id), List<object>> _sent = [];
    private readonly Dictionary<(Guid Ws, string Id), List<object>> _received = [];
    private readonly Timer _flushTimer;

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// The message's own MSH-7 instant, or null when it does not have one.
    /// </summary>
    /// <remarks>
    /// <see cref="ParsedMessage.StartTime"/> is not forwarded as-is: it carries
    /// <see cref="DateTimeOffset.MinValue"/> when MSH-7 was missing or unreadable, and a feed rendering that
    /// would show year 0001 as a timestamp. The Receiver's side makes the same distinction, for the same reason.
    /// </remarks>
    private static DateTimeOffset? MessageTimeOf(ParsedMessage message)
        => message.Segment(Hl7Segments.Msh) is null || message.StartTime == DateTimeOffset.MinValue
            ? null
            : message.StartTime;

    /// <summary>
    /// Two MSH fields joined by a pipe, as the Receiver reports its own routing pair.
    /// </summary>
    /// <remarks>
    /// A pipe rather than two columns because an application and its facility are read together; the Receiver
    /// has rendered them this way since before there was a Simulator column to match, and the shared registry
    /// entry expects one string.
    /// </remarks>
    private static string Routing(ParsedMessage? message, int appPosition, int facilityPosition)
        => message is null
            ? string.Empty
            : $"{message.Field(Hl7Segments.Msh, appPosition)}|{message.Field(Hl7Segments.Msh, facilityPosition)}";

    private void OnSent(StreamInstance inst, SentMessage m)
    {
        SentNotification n = m.Send;
        // One lookup for everything read off the message, rather than one per field.
        ParsedMessage? sentMessage = n.SourceIndex < inst.Messages.Count ? inst.Messages[n.SourceIndex] : null;
        var item = new
        {
            messageIndex = n.SourceIndex,
            loopNumber = n.LoopNumber,
            msgType = sentMessage?.MsgType ?? string.Empty,
            sentAtUtc = n.SentAtUtc,
            byteLength = n.ByteLength,
            ack = n.Ack.ToString(),
            // Carried on the feed item rather than fetched per row: a finding is the reason an operator looks at
            // a row at all, so it has to be visible in the list without a round trip per message.
            ackFindings = m.AckFindings,
            // MSH-10 relates a row to whatever answered it — an ACK names it in MSA-2, so a correlation finding
            // is unreadable without the id beside it. Extracted here, server-side, rather than parsed in the
            // renderer from the raw message: the backend already owns parsing and doing it twice would drift.
            // The id the send actually carried when the stream issues fresh ones, since that is the id an ACK names.
            controlId = n.SendIdentifier ?? sentMessage?.Field(Hl7Segments.Msh, 10) ?? string.Empty,
            messageTime = sentMessage is null ? null : MessageTimeOf(sentMessage),
            // MSH-3..6 come from the message, not from the stream’s connection settings, so they vary across a
            // set and are worth a column here as much as on the received side.
            sender = Routing(sentMessage, 3, 4),
            receiver = Routing(sentMessage, 5, 6),
            // Component 1 of PID-3’s first repetition. Read through the accessor rather than split here,
            // because splitting components before repetitions turns two identifiers into one wrong one.
            patientId = sentMessage?.Component(Hl7Segments.Pid, 3, 1) ?? string.Empty
        };
        lock (_lock)
        {
            (Guid WorkspaceId, string StreamId) key = (inst.WorkspaceId, inst.StreamId);
            if (!_sent.TryGetValue(key, out List<object>? list))
            {
                _sent[key] = list = [];
            }

            list.Add(item);
        }
    }

    private void OnReceived(ReceiverEndpoint ep, Hl7.Receiver.Models.ReceivedNotification n)
    {
        var item = new
        {
            index = n.Index,
            msgType = n.MsgType,
            sender = n.Sender,
            receivedAtUtc = n.ReceivedAtUtc,
            byteLength = n.ByteLength,
            // The code sent, not a flag that one was: the same shape as the sent feed's `ack`, so both feeds say
            // AA / AE / AR / NoAck and one colour rule reads either.
            ack = n.Ack.ToString(),
            // Extracted on the receiver's own inbound path, beside the sender it already pulls out, so the two
            // feeds carry the same fields under the same names and their column registries can stay in step.
            controlId = n.ControlId,
            messageTime = n.MessageTime,
            receiver = n.Receiver,
            patientId = n.PatientId
        };
        lock (_lock)
        {
            (Guid WorkspaceId, string ReceiverId) key = (ep.WorkspaceId, ep.ReceiverId);
            if (!_received.TryGetValue(key, out List<object>? list))
            {
                _received[key] = list = [];
            }

            list.Add(item);
        }
    }

    private void Flush()
    {
        List<(Guid Ws, string Id, List<object> Items)> sentBatches;
        List<(Guid Ws, string Id, List<object> Items)> recvBatches;
        lock (_lock)
        {
            sentBatches = [.. _sent.Select(kv => (kv.Key.Ws, kv.Key.Id, kv.Value))];
            recvBatches = [.. _received.Select(kv => (kv.Key.Ws, kv.Key.Id, kv.Value))];
            _sent.Clear();
            _received.Clear();
        }

        foreach ((Guid workspaceId, string id, List<object> items) in sentBatches)
        {
            Push("MessagesSent", new { workspaceId, streamId = id, items });
        }

        foreach ((Guid workspaceId, string id, List<object> items) in recvBatches)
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
