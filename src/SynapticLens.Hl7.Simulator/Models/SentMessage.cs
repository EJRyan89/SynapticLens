using SynapticLens.Core.Timing;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Simulator.Models;

/// <summary>
/// One message sent, plus what the Simulator makes of the acknowledgement that came back.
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
/// <remarks>
/// This exists because <see cref="SentNotification"/> is Core's, and Core must never learn HL7. Core carries the
/// response bytes; the meaning of those bytes is added here, at the first layer entitled to know what HL7 is.
/// </remarks>
public sealed record SentMessage(SentNotification Send, IReadOnlyList<ValidationResult> AckFindings);
