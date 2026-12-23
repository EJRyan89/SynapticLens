using SynapticLens.Core.Net;
using SynapticLens.Hl7.Receiver.Models;

namespace SynapticLens.Api.Endpoints;

/// <summary>
/// One row of the Receiver's live feed: a message a receiver took in.
/// </summary>
/// <remarks>
/// <b>One type for both ways a row reaches the renderer</b> — pushed in a <c>MessagesReceived</c> hub event, and
/// read back by <c>GET /api/receivers/feed</c> after a connection that was not up — so the two cannot describe one
/// message differently. The renderer keys a received row on its receiver and <see cref="Index"/>, which is what
/// lets it drop a row that arrived both ways. Its fields match <see cref="SentFeedItem"/>'s wherever the shared
/// feed columns read them.
/// </remarks>
/// <param name="Index">Arrival order on this receiver, from zero — also what reading the message back asks for.</param>
/// <param name="MsgType">MSH-9 verbatim.</param>
/// <param name="Sender">MSH-3 and MSH-4, joined by a pipe.</param>
/// <param name="ReceivedAtUtc">When it arrived — wire time, not the sender's own timestamp.</param>
/// <param name="ByteLength">Size of the message received.</param>
/// <param name="Ack">The acknowledgement code this receiver sent, or <c>NoAck</c> when the sender asked for none.</param>
/// <param name="ControlId">MSH-10; empty when there is no MSH.</param>
/// <param name="MessageTime">MSH-7, or null when the message carries no readable one.</param>
/// <param name="Receiver">MSH-5 and MSH-6, joined by a pipe.</param>
/// <param name="PatientId">PID-3 component 1 of its first repetition; empty when there is no PID.</param>
public sealed record ReceivedFeedItem(
    int Index,
    string MsgType,
    string Sender,
    DateTimeOffset ReceivedAtUtc,
    int ByteLength,
    AckCode Ack,
    string ControlId,
    DateTimeOffset? MessageTime,
    string Receiver,
    string PatientId)
{
    /// <summary>
    /// The row a received message makes.
    /// </summary>
    public static ReceivedFeedItem From(ReceivedNotification n)
        => new(
            n.Index,
            n.MsgType,
            n.Sender,
            n.ReceivedAtUtc,
            n.ByteLength,
            n.Ack,
            n.ControlId,
            n.MessageTime,
            n.Receiver,
            n.PatientId);
}
