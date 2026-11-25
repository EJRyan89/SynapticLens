namespace SynapticLens.Core.Streaming;

/// <summary>
/// Event lines a worker writes to stdout (one JSON object per line), relayed to SignalR by the host.
/// </summary>
public sealed record WorkerEvent(
    string Type,                 // "listening" | "sent" | "looped" | "complete" | "error"
    int? SourceIndex = null,
    int? LoopNumber = null,
    DateTimeOffset? SentAtUtc = null,
    int? ByteLength = null,
    string? Ack = null,
    // "sent" only: the acknowledgement's bytes, base64 so they survive a JSON line intact. The in-process
    // path hands these up on SentNotification; without the same here a stream dispatched to a worker would
    // skip ACK validation entirely and nothing would report it. CLAUDE.md requires both runnables to relay
    // identical events, and this is the half that fails silently.
    string? RawResponseBase64 = null,
    string? Detail = null,
    // "listening" only: the port a Server-role worker bound, so a worker-hosted stream can report the same
    // bound-and-waiting state an in-process one does. Without it a high-frequency Server stream claimed to be
    // Running while the worker was still waiting for a peer, and never announced a port at all.
    int? BoundPort = null,
    // "sent" only: the identifier the worker wrote into this send, when its slot had a span. Relayed for the same
    // reason as the acknowledgement's bytes: correlation compares against the id actually sent, and a dispatched
    // stream missing it would fall back to the source's and report every rewritten send as a mismatch.
    string? SendIdentifier = null);
