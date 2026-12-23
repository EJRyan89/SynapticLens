using SynapticLens.Core.Timing;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Simulator.Models;

/// <summary>
/// One message sent, what it was, and what the Simulator makes of the acknowledgement that came back.
/// </summary>
/// <param name="Send">
/// The transport-level facts, exactly as Core reported them.
/// </param>
/// <param name="AckFindings">
/// Structural and correlation problems with the acknowledgement, empty when it was clean, when checking is
/// switched off, or when nothing came back at all. An absent acknowledgement is not a finding here: whether
/// silence is a defect depends on what the sender asked for in MSH-15/16, and
/// <see cref="SentNotification.Ack"/> already reports it as <c>NoAck</c>.
/// </param>
/// <param name="MsgType">MSH-9 verbatim, e.g. <c>ADT^A01</c>; empty when the message has none.</param>
/// <param name="ControlId">
/// The MSH-10 this send carried: the fresh one when the stream issues them, otherwise the source's own. It is the
/// id an acknowledgement names in MSA-2, so it is what relates a row to whatever answered it.
/// </param>
/// <param name="Sender">The sending application and facility, MSH-3 and MSH-4, joined by a pipe.</param>
/// <param name="Receiver">The receiving application and facility, MSH-5 and MSH-6, joined by a pipe.</param>
/// <param name="PatientId">PID-3 component 1 of its first repetition; empty when there is no PID.</param>
/// <param name="MessageTime">MSH-7, or null when the message carries no readable one.</param>
/// <remarks>
/// This exists because <see cref="SentNotification"/> is Core's, and Core must never learn HL7. Core carries the
/// response bytes; the meaning of those bytes is added here, at the first layer entitled to know what HL7 is.
/// <para>
/// <b>What the message was is read at the moment it was sent</b>, as the Receiver's <c>ReceivedNotification</c>
/// reads it on arrival, and for the reason that makes the two alike: a stream's source can be changed after it
/// stops, so reading <c>Messages[SourceIndex]</c> later would describe a send by a message it never sent. The
/// stream keeps these in <see cref="StreamInstance.RecentSends"/> for a feed to read back.
/// </para>
/// </remarks>
public sealed record SentMessage(
    SentNotification Send,
    IReadOnlyList<ValidationResult> AckFindings,
    string MsgType,
    string ControlId,
    string Sender,
    string Receiver,
    string PatientId,
    DateTimeOffset? MessageTime);
