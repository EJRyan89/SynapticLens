namespace SynapticLens.Hl7.Core.Models;

/// <summary>
/// A parsed HL7 v2 message. <see cref="Segments"/> maps a segment id to its occurrences; each
/// occurrence is a field array where index 0 is the segment id and index N is field N (1-based),
/// normalized so MSH-N aligns to index N (MSH-1 = field separator, MSH-2 = encoding chars).
/// </summary>
public sealed record ParsedMessage(
    int Index,
    string Raw,
    IReadOnlyDictionary<string, List<string[]>> Segments,
    string MsgType,
    DateTimeOffset StartTime,
    DateTimeOffset? EndTime,
    TimeSpan? Duration,
    int ByteLength)
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// Encoding characters declared in MSH-2 (component ^, repetition ~, escape \, subcomponent &amp;).
    /// </summary>
    public EncodingChars Encoding { get; init; } = EncodingChars.Default;

    /// <summary>
    /// Segments in original file order (id + field array), preserving interleaved repeats for faithful re-encoding.
    /// </summary>
    public IReadOnlyList<(string Id, string[] Fields)> OrderedSegments { get; init; } = [];

    /// <summary>
    /// An occurrence of a segment — the first unless another is named — or null when the message carries fewer.
    /// </summary>
    /// <param name="id">The segment id, e.g. <see cref="Hl7Segments.Obx"/>.</param>
    /// <param name="occurrence">
    /// Which occurrence, 1-based over the segments sharing <paramref name="id"/> in document order — the count
    /// <c>ValidationResult.SegmentOccurrence</c> reports, so a finding about the third OBX and a path naming it
    /// mean the same segment.
    /// </param>
    public string[]? Segment(string id, int occurrence = 1)
        => occurrence >= 1 && Segments.TryGetValue(id, out List<string[]>? occ) && occ.Count >= occurrence
            ? occ[occurrence - 1]
            : null;

    /// <summary>
    /// Field <paramref name="position"/> of the first <paramref name="segmentId"/> occurrence, or empty when
    /// either is absent.
    /// </summary>
    /// <param name="segmentId">The segment to read, e.g. <see cref="Hl7Segments.Msh"/>.</param>
    /// <param name="position">
    /// The 1-based field number, per the indexing described on this type — so <c>MSH-10</c> is
    /// <c>position: 10</c>. Position 0 is the segment id itself.
    /// </param>
    /// <remarks>
    /// Deliberately takes a <em>position</em> and offers no named accessors. Field positions are expected to
    /// become profile-configurable (see the note in <see cref="Hl7Segments"/>), so a <c>ControlId</c> property
    /// would bake MSH-10 into the model and be the wrong shape to migrate — whereas this signature is unchanged
    /// on the day the number arrives from a layout rather than a literal.
    /// <para>
    /// It exists because three projects had each written it privately, with three different bounds-check
    /// idioms between them; a helper nobody can find is one the next person writes again. Callers holding a
    /// segment and reading several fields off it with per-field fallbacks (<see cref="Hl7Validator"/>,
    /// <c>AckBuilder</c>) are doing different work and keep their inline reads — routing them through here
    /// would turn one lookup into one per field.
    /// </para>
    /// </remarks>
    public string Field(string segmentId, int position)
    {
        string[]? segment = Segment(segmentId);
        return segment is not null && position >= 0 && position < segment.Length ? segment[position] : string.Empty;
    }

    /// <summary>
    /// Component <paramref name="component"/> of the <em>first repetition</em> of field
    /// <paramref name="position"/>, or empty when any part of that path is absent.
    /// </summary>
    /// <param name="segmentId">The segment to read, e.g. <see cref="Hl7Segments.Pid"/>.</param>
    /// <param name="position">The 1-based field number, as <see cref="Field"/> takes.</param>
    /// <param name="component">The 1-based component number. A field with no separator is its own component 1.</param>
    /// <param name="repetition">
    /// Which repetition of the field to read, 1-based. Defaults to the first, which is what a path with no
    /// repetition index means.
    /// </param>
    /// <remarks>
    /// <b>Repetitions are split before components, and the order matters.</b> A repeating field like
    /// <c>12345~98765^^^HOSP</c> read component-first yields <c>12345~98765</c> — a value that looks like an
    /// identifier and is two of them. PID-3 repeats in ordinary traffic, so this is not an exotic case.
    /// <para>
    /// The split itself is <see cref="SegmentFields.ComponentOf"/>, which every reader of a component goes
    /// through — this one, and the rules that hold a segment occurrence's fields and cannot name it by id. One
    /// implementation because there is one answer.
    /// </para>
    /// </remarks>
    public string Component(string segmentId, int position, int component, int repetition = 1)
        => SegmentFields.ComponentOf(Repetition(segmentId, position, repetition), component, Encoding);

    /// <summary>
    /// One repetition of a field, whole, or empty when the field or that repetition is absent.
    /// </summary>
    /// <param name="segmentId">The segment to read.</param>
    /// <param name="position">The 1-based field number, as <see cref="Field"/> takes.</param>
    /// <param name="repetition">Which repetition, 1-based. The first is what an unindexed path means.</param>
    /// <remarks>
    /// "Split this field into repetitions" is <see cref="SegmentFields.RepetitionOf"/>, and this names a field
    /// by segment id for it. That split stays one implementation precisely so no two readers disagree about the
    /// order of the splits — reading components first turns <c>12345~98765^^^HOSP</c> into one identifier that is
    /// really two.
    /// </remarks>
    public string Repetition(string segmentId, int position, int repetition = 1)
        => SegmentFields.RepetitionOf(Field(segmentId, position), repetition, Encoding);

    #endregion
}

/// <summary>
/// HL7 delimiter set, derived from MSH-1/MSH-2.
/// </summary>
public sealed record EncodingChars(char Field, char Component, char Repetition, char Escape, char Subcomponent)
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// The recommended MSH-2 encoding characters (component ^, repetition ~, escape \, subcomponent &amp;).
    /// </summary>
    public const string DefaultEncodingCharacters = "^~\\&";

    public static readonly EncodingChars Default = new('|', '^', '~', '\\', '&');

    #endregion
}

