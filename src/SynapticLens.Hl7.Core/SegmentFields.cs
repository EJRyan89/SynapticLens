using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core;

/// <summary>
/// Bounds-checked reads over a segment already split into its fields: the per-occurrence counterpart of
/// <see cref="ParsedMessage.Field"/> and <see cref="ParsedMessage.Component"/>, which read one segment looked up
/// by id.
/// </summary>
/// <remarks>
/// Both readers exist because both questions are asked. A rule walking every OBX in a message holds each
/// occurrence's fields and cannot name it by segment id, while a rule asking about MSH-9 can. What they must not
/// do is disagree about what a component is, so the two splits below are the one implementation of that order
/// and <see cref="ParsedMessage"/> reads through them.
/// </remarks>
public static class SegmentFields
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    /// <summary>
    /// One field of an already-split segment, or empty where the segment stops short of it.
    /// </summary>
    /// <param name="fields">The segment as the parser split it: index N is field N.</param>
    /// <param name="position">The 1-based field number.</param>
    /// <remarks>
    /// The bounds-checked read <see cref="ParsedMessage.Field"/> gives for a segment looked up by id, for code
    /// that already holds the split fields. Written once here because the waveform timing rules read four
    /// positions across two segments, and the inline conditional repeated four times is what the validator's
    /// older three-different-idioms problem looked like.
    /// </remarks>
    public static string FieldAt(string[] fields, int position)
        => position < fields.Length ? fields[position] : string.Empty;

    /// <summary>
    /// The 1-based component of the <em>first repetition</em> of a 1-based field, or empty when any part of that
    /// path is absent.
    /// </summary>
    /// <param name="fields">The segment as the parser split it: index N is field N.</param>
    /// <param name="field">The 1-based field number.</param>
    /// <param name="component">The 1-based component number. A value with no separator is its own component 1.</param>
    /// <param name="encoding">The message's own separators, so values split as it wrote them.</param>
    /// <remarks>
    /// The first repetition is what a path carrying no repetition index means, matching
    /// <see cref="ParsedMessage.Component"/>. A rule that means every repetition splits the field itself with
    /// <see cref="RepetitionOf"/> — the profile value-set bindings do, their published targets naming every
    /// occurrence.
    /// </remarks>
    public static string ComponentAt(string[] fields, int field, int component, EncodingChars encoding)
        => ComponentOf(RepetitionOf(FieldAt(fields, field), 1, encoding), component, encoding);

    /// <summary>
    /// One repetition of a field's value, whole, or empty when that repetition is absent.
    /// </summary>
    /// <param name="field">The field's whole value, repetitions and all.</param>
    /// <param name="repetition">Which repetition, 1-based. The first is what an unindexed path means.</param>
    /// <param name="encoding">The message's own separators, so values split as it wrote them.</param>
    /// <remarks>
    /// <b>Repetitions split before components, and the order matters.</b> A repeating field like
    /// <c>12345~98765^^^HOSP</c> read component-first yields <c>12345~98765</c> — a value that looks like an
    /// identifier and is two of them. PID-3 repeats in ordinary traffic, so this is not an exotic case.
    /// </remarks>
    public static string RepetitionOf(string field, int repetition, EncodingChars encoding)
    {
        if (field.Length == 0 || repetition < 1)
        {
            return string.Empty;
        }

        string[] repetitions = field.Split(encoding.Repetition);
        return repetition <= repetitions.Length ? repetitions[repetition - 1] : string.Empty;
    }

    /// <summary>
    /// The 1-based component of a value already reduced to one repetition, or empty when it is absent.
    /// </summary>
    /// <param name="value">One repetition of a field, as <see cref="RepetitionOf"/> returns.</param>
    /// <param name="component">The 1-based component number. A value with no separator is its own component 1.</param>
    /// <param name="encoding">The message's own separators, so values split as it wrote them.</param>
    /// <remarks>
    /// Takes a repetition rather than a field, so a caller cannot reach a component without having decided which
    /// repetition it meant. That is the whole defence against the component-first split: the type does not admit
    /// the wrong order, rather than a comment asking for the right one.
    /// </remarks>
    public static string ComponentOf(string value, int component, EncodingChars encoding)
    {
        if (component < 1)
        {
            return string.Empty;
        }

        string[] components = value.Split(encoding.Component);
        return component <= components.Length ? components[component - 1] : string.Empty;
    }

    #endregion
}
