using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Generator;

/// <summary>
/// What to synthesize: the message type, how many, who is sending/receiving, and the patient they are about.
/// </summary>
/// <remarks>
/// The routing defaults are deliberately non-empty. Under IHE the sending/receiving application and facility
/// (MSH-3..6) are required (R+), so a spec that left them blank would generate messages our own validator
/// rejects — the generator's whole point is to emit what the validator requires.
/// </remarks>
public sealed record GenerationSpec
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// Message type to generate, e.g. <c>ADT^A01</c>. Must be a known structure.
    /// </summary>
    public required string MsgType { get; init; }

    /// <summary>
    /// The conformance target to generate for — it sets MSH-12 and is the standard the output is expected to
    /// validate clean against.
    /// </summary>
    public Hl7Standard Standard { get; init; } = Hl7Standard.Default;

    /// <summary>
    /// How many messages to synthesize.
    /// </summary>
    public int Count { get; init; } = 1;

    /// <summary>
    /// MSH-3 sending application.
    /// </summary>
    public string SendingApplication { get; init; } = "SynapticLens";

    /// <summary>
    /// MSH-4 sending facility.
    /// </summary>
    public string SendingFacility { get; init; } = "SYNLENS";

    /// <summary>
    /// MSH-5 receiving application.
    /// </summary>
    public string ReceivingApplication { get; init; } = "Peer";

    /// <summary>
    /// MSH-6 receiving facility.
    /// </summary>
    public string ReceivingFacility { get; init; } = "PEERFAC";

    /// <summary>
    /// PID-3 patient identifier.
    /// </summary>
    public string PatientId { get; init; } = "MRN0001";

    /// <summary>
    /// PID-5 family name.
    /// </summary>
    public string PatientFamilyName { get; init; } = "Doe";

    /// <summary>
    /// PID-5 given name.
    /// </summary>
    public string PatientGivenName { get; init; } = "Jane";

    /// <summary>
    /// PID-7 date of birth, or null to leave it unvalued.
    /// </summary>
    /// <remarks>
    /// A <see cref="DateOnly"/> rather than a string, so it cannot carry a value the profiles' own DTM format
    /// constraint rejects. The demographics below default to unset for the same reason the routing fields above
    /// default to values: MSH-3..6 are required under IHE and PID-7..13 are <em>required-but-may-be-empty</em>,
    /// so populating these is an improvement to offer rather than a floor to meet.
    /// </remarks>
    public DateOnly? PatientBirthDate { get; init; }

    /// <summary>
    /// PID-8 administrative sex, or null to leave it unvalued.
    /// </summary>
    public AdministrativeSex? PatientSex { get; init; }

    /// <summary>
    /// PID-11.1 street address.
    /// </summary>
    /// <remarks>
    /// The address arrives as its parts, and the generator assembles the XAD — the same division of labour
    /// <see cref="PatientFamilyName"/> and <see cref="PatientGivenName"/> already have over XPN. A caller
    /// never writes a component separator, which is what keeps the composite's layout one fact in one place.
    /// </remarks>
    public string PatientStreet { get; init; } = string.Empty;

    /// <summary>
    /// PID-11.3 city.
    /// </summary>
    public string PatientCity { get; init; } = string.Empty;

    /// <summary>
    /// PID-11.4 state or province.
    /// </summary>
    public string PatientState { get; init; } = string.Empty;

    /// <summary>
    /// PID-11.5 zip or postal code.
    /// </summary>
    public string PatientPostalCode { get; init; } = string.Empty;

    /// <summary>
    /// PID-13 home telephone number — the digits alone; the generator places them within the XTN.
    /// </summary>
    /// <remarks>
    /// Not the whole field, because the whole field is where this goes wrong: the PCD profiles type PID-13 as
    /// <c>XTN_PCD</c>, whose component 1 is <em>not supported</em> while components 2 and 3 are required, so a
    /// number written into the obvious first component generates a message this library's own validator
    /// rejects. Taking the number and building the composite is what makes that unrepresentable.
    /// </remarks>
    public string PatientPhone { get; init; } = string.Empty;

    /// <summary>
    /// Spacing between successive message timestamps (MSH-7). Non-zero spacing is what makes a multi-message
    /// source replayable in the Simulator's timestamp-delta mode.
    /// </summary>
    public int IntervalMs { get; init; } = 1000;

    /// <summary>
    /// Timestamp of the first message; defaults to now (UTC) when unset.
    /// </summary>
    public DateTimeOffset? StartAt { get; init; }

    /// <summary>
    /// Field-level edits applied after each message is synthesized, addressed by <see cref="Hl7Path"/>.
    /// </summary>
    /// <remarks>
    /// The escape hatch from the typed properties above, which reach only the handful of fields the templates
    /// expose. Each field states whether its values apply uniformly or cycle across the set — the latter is what
    /// makes a generated source carry several patients or devices rather than one repeated N times, which
    /// matters because <c>DeviceTracker</c> groups on MSH-3|MSH-4 and so sees a uniform set as a single device.
    /// See <see cref="GeneratedField"/> for what a path can and cannot reach.
    /// </remarks>
    public IReadOnlyList<GeneratedField> Fields { get; init; } = [];

    /// <summary>
    /// Locally defined segments each message carries after the ones its structure requires, in this order — ids
    /// only, valued through <c>Fields</c> like any other segment.
    /// </summary>
    /// <remarks>
    /// HL7 v2.6 §2.11.1 lets a site add Z-segments to an HL7 message. Only <em>local</em> ones, because a standard
    /// optional segment has a position the structure map does not record, while a local one conventionally goes
    /// last. An id that is not <c>Z</c> and two upper-case letters or digits is refused, as is one listed twice
    /// (a second instance is asked for through <see cref="Instances"/>, the one way to ask for any) and one an
    /// applied profile defines — IHE PAM places <c>ZBE</c>, so under PAM it is not local.
    /// <para>
    /// A profile's structure names no local segment, so the validator reports each message's first one as
    /// <c>Profile-LocalSegment</c>; it still checks the rest of the message in place, because a trailing run of
    /// local segments is set aside before placement.
    /// </para>
    /// </remarks>
    public IReadOnlyList<string> LocalSegments { get; init; } = [];

    /// <summary>
    /// Standard optional segments each message carries in addition to the ones its structure requires, each at
    /// the position the conformance target's profile publishes for it — ids only, valued through <c>Fields</c>
    /// like any other segment.
    /// </summary>
    /// <remarks>
    /// The counterpart to <see cref="LocalSegments"/>, and it differs in one way worth stating: <strong>the order
    /// these are listed in does not matter</strong>. A local segment has no published position, so it is emitted
    /// where it was put; a standard one does, so the structure decides. Which segments are on offer for a target
    /// and type is <see cref="Hl7MessageGenerator.OptionalSegmentsFor"/>, and a caller is expected to read it
    /// rather than mirror it.
    /// <para>
    /// An entry is refused where the target's profiles publish no structure for the type (there is then no
    /// position to place it at), where the structure places the name at several positions (no caller naming it
    /// could say which), where the profile marks it not supported, where the message already carries it, and
    /// where this build cannot fill a field the profile requires of it.
    /// </para>
    /// <para>
    /// Unlike a local segment, one of these costs the verdict nothing: the structure places it, so §8.2's first
    /// guarantee holds unchanged and the message still validates with no findings.
    /// </para>
    /// </remarks>
    public IReadOnlyList<string> OptionalSegments { get; init; } = [];

    /// <summary>
    /// How many instances of a segment each message carries, where that is more than one — each then reached by
    /// its own path, <c>OBX[2].5</c>.
    /// </summary>
    /// <remarks>
    /// Applies to a segment the message carries once: a required one the structure names once, an
    /// <see cref="OptionalSegments"/> entry, or a <see cref="LocalSegments"/> entry. The instances are emitted as a
    /// run where the one would be, their set ids numbering them in order, so the order this list is in does not
    /// matter.
    /// <para>
    /// <strong>How many a position admits is the conformance target's to say.</strong> Where a profile publishes
    /// the structure, its bounds decide; where none does, the base standard's own repeating groups do; a local
    /// segment is unbounded. What is on offer is <see cref="Hl7MessageGenerator.RepeatableSegmentsFor"/>. An entry
    /// is refused where it names a segment twice, asks for fewer than one, names a segment the message does not
    /// carry once, or asks for more than the position admits.
    /// </para>
    /// </remarks>
    public IReadOnlyList<SegmentInstances> Instances { get; init; } = [];

    #endregion
}
