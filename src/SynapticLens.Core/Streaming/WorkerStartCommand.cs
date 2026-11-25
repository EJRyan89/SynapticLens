using SynapticLens.Core.Models;
using SynapticLens.Core.Timing;

namespace SynapticLens.Core.Streaming;

/// <summary>
/// Sent to a worker subprocess on stdin (single JSON line). Byte payloads serialize as base64.
/// </summary>
public sealed record WorkerStartCommand(
    SendSchedule Schedule,
    TransportOptions Transport,
    int LoopCount,
    DateTimeOffset Epoch);
