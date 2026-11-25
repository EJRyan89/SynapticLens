namespace SynapticLens.Api.Endpoints;

/// <summary>
/// A single message from a stream or receiver capture: index, type, raw text, start time, and byte length.
/// </summary>
public sealed record MessageDetail(
    int Index,
    string MsgType,
    string Raw,
    DateTimeOffset StartTime,
    int ByteLength);
