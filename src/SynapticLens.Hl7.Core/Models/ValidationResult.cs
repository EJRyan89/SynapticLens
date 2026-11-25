namespace SynapticLens.Hl7.Core.Models;

public enum Severity { Error, Warning }

/// <summary>
/// A single HL7 v2 / IHE conformance finding for one message.
/// </summary>
/// <param name="MessageIndex">The message's position in the set it was validated with.</param>
/// <param name="Severity">Whether the finding is a verdict on the message or a note about it.</param>
/// <param name="RuleName">The stable rule identifier — see <see cref="ValidationRules"/>.</param>
/// <param name="Segment">The segment id the finding is about, e.g. <c>OBX</c>.</param>
/// <param name="SegmentOccurrence">
/// Which occurrence of <paramref name="Segment"/> this is about: 1-based, counting segments that share the id in
/// document order, so <c>3</c> is the third OBX in the message. Null where no single occurrence is meant — a
/// segment reported <em>missing</em> has none, and neither does a finding about the message as a whole.
/// <para>
/// Required rather than defaulted, on the same reasoning as <c>ImportRegistry.Add</c>: a site that forgets it
/// produces a finding the report describes wrongly, with nothing failing. Device messages carry twenty or more
/// OBX segments, so without it a repeated defect is three identical rows naming no segment anyone can find.
/// </para>
/// </param>
/// <param name="FieldIndex">The 1-based field position, or null where the finding is about the segment.</param>
/// <param name="Detail">The operator-facing sentence.</param>
public sealed record ValidationResult(
    int MessageIndex,
    Severity Severity,
    string RuleName,
    string Segment,
    int? SegmentOccurrence,
    int? FieldIndex,
    string Detail);
