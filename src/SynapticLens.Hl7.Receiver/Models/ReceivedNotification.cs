using SynapticLens.Core.Net;

namespace SynapticLens.Hl7.Receiver.Models;

/// <summary>
/// Lightweight per-message notification for the live feed.
/// </summary>
/// <param name="Index">0-based arrival order on this receiver.</param>
/// <param name="MsgType">MSH-9 verbatim, e.g. <c>ADT^A01</c>.</param>
/// <param name="Sender">The sending application and facility, MSH-3 and MSH-4, joined by a pipe.</param>
/// <param name="Receiver">
/// The receiving application and facility, MSH-5 and MSH-6, joined by a pipe. Empty when there is no MSH.
/// Read from the message rather than from this receiver’s own configuration, so it says who the sender
/// addressed — which is not always who actually got it.
/// </param>
/// <param name="ReceivedAtUtc">When the message arrived — wire time, not the sender's own timestamp.</param>
/// <param name="ByteLength">Size of the message received.</param>
/// <param name="Ack">
/// The acknowledgement code that went back — AA, or AE when validating the message found an error, or AR when it
/// could not be parsed — or <see cref="AckCode.NoAck"/> when the sender's MSH-15/16 asked for none. The receiver's
/// verdict on the message, which is why the feed shows the code and not merely that a reply was sent.
/// </param>
/// <param name="PatientId">
/// PID-3 component 1 of its first repetition — the patient identifier itself, without the assigning
/// authority that follows it. Empty when the message carries no PID.
/// </param>
/// <param name="ControlId">
/// MSH-10, the sender's own identifier for this message. Empty when there is no MSH to read it from. This is
/// the id an acknowledgement names in MSA-2, so it is what relates a message to whatever answered it.
/// </param>
/// <param name="MessageTime">
/// MSH-7, the instant the sender stamped on the message — distinct from <paramref name="ReceivedAtUtc"/>, and
/// the pair is the point: the gap between them is transit and replay timing. Null when the message carries no
/// readable MSH-7.
/// </param>
public sealed record ReceivedNotification(
    int Index,
    string MsgType,
    string Sender,
    DateTimeOffset ReceivedAtUtc,
    int ByteLength,
    AckCode Ack,
    string Receiver,
    string PatientId,
    string ControlId,
    DateTimeOffset? MessageTime);
