using SynapticLens.Core.Net;
using SynapticLens.Hl7.Core.Models;
using SynapticLens.Hl7.Simulator.Models;

namespace SynapticLens.Api.Endpoints;

/// <summary>
/// One row of the Simulator's live feed: a message a stream sent.
/// </summary>
/// <remarks>
/// <b>One type for both ways a row reaches the renderer</b> — pushed in a <c>MessagesSent</c> hub event, and read
/// back by <c>GET /api/streams/feed</c> after a connection that was not up — so the two cannot describe one send
/// differently. The renderer keys a sent row on its stream, loop, index and <see cref="SentAtUtc"/>, which is what
/// lets it drop a row that arrived both ways. Its fields match <see cref="ReceivedFeedItem"/>'s wherever the
/// shared feed columns read them.
/// </remarks>
/// <param name="MessageIndex">The message's position in the stream's source set.</param>
/// <param name="LoopNumber">Which pass over the set this send was.</param>
/// <param name="MsgType">MSH-9 verbatim.</param>
/// <param name="SentAtUtc">When it went — wire time, not the message's own timestamp.</param>
/// <param name="ByteLength">Size of the message sent.</param>
/// <param name="Ack">The acknowledgement code that came back, or <c>NoAck</c> when none did.</param>
/// <param name="AckFindings">
/// What is wrong with the acknowledgement, empty when it was clean, when checking is off, or when none came back.
/// Carried on the row rather than fetched per row, because a finding is the reason an operator looks at a row.
/// </param>
/// <param name="ControlId">The MSH-10 this send carried: the fresh one when the stream issues them.</param>
/// <param name="MessageTime">MSH-7, or null when the message carries no readable one.</param>
/// <param name="Sender">MSH-3 and MSH-4, joined by a pipe.</param>
/// <param name="Receiver">MSH-5 and MSH-6, joined by a pipe.</param>
/// <param name="PatientId">PID-3 component 1 of its first repetition; empty when there is no PID.</param>
public sealed record SentFeedItem(
    int MessageIndex,
    int LoopNumber,
    string MsgType,
    DateTimeOffset SentAtUtc,
    int ByteLength,
    AckCode Ack,
    IReadOnlyList<ValidationResult> AckFindings,
    string ControlId,
    DateTimeOffset? MessageTime,
    string Sender,
    string Receiver,
    string PatientId)
{
    /// <summary>
    /// The row a send makes.
    /// </summary>
    public static SentFeedItem From(SentMessage m)
        => new(
            m.Send.SourceIndex,
            m.Send.LoopNumber,
            m.MsgType,
            m.Send.SentAtUtc,
            m.Send.ByteLength,
            m.Send.Ack,
            m.AckFindings,
            m.ControlId,
            m.MessageTime,
            m.Sender,
            m.Receiver,
            m.PatientId);
}
