using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core;

/// <summary>
/// A parsed 1-based HL7 address: <c>SEG[[n]].field[[n]][.component[.subcomponent]]</c>.
/// </summary>
/// <param name="Segment">The 2–4 character segment id, upper-cased.</param>
/// <param name="Field">The 1-based field number.</param>
/// <param name="Repetition">
/// Which repetition of the field is addressed, 1-based. **A path with no <c>[n]</c> addresses the first**, and
/// this is a plain <c>int</c> rather than a nullable one so that default is in the type rather than in prose.
/// </param>
/// <param name="Component">The 1-based component, or null for the whole repetition.</param>
/// <param name="Subcomponent">The 1-based subcomponent, or null for the whole component.</param>
/// <param name="SegmentOccurrence">
/// Which occurrence of <paramref name="Segment"/> is addressed, 1-based over the segments sharing its id in
/// document order — the count <c>ValidationResult.SegmentOccurrence</c> reports, and the one the UI renders as
/// <c>OBX[3]</c>. **A path with no <c>[n]</c> on the segment addresses the first**, which is what every path meant
/// before a segment could be indexed; a plain <c>int</c> for the reason <paramref name="Repetition"/> is one.
/// </param>
public readonly record struct Hl7PathRef(
    string Segment,
    int Field,
    int Repetition,
    int? Component,
    int? Subcomponent,
    int SegmentOccurrence = 1);

/// <summary>
/// Parses and resolves HL7 field addressing like "PV1.3.1.2", or "OBX[2].5" for a later occurrence of a segment.
/// </summary>
public static class Hl7Path
{
    #region Non-Public Data Members

    /// <summary>
    /// The largest index any level of a path may name. No segment in any version defines a field past a few dozen,
    /// nor any data type a component past a few dozen, so three digits leaves room for anything real; what it
    /// excludes is an index nobody could mean, which the writer would otherwise honour by growing the message to
    /// that size — <c>PID.2147483647</c> allocated two billion fields and overflowed.
    /// </summary>
    private const int MaxIndex = 999;

    #endregion

    #region Non-Public Properties/Methods

    private static bool IsIndex(int value)
        => value is >= 1 and <= MaxIndex;

    private static void Grow(List<string> list, int count)
    {
        while (list.Count < count)
        {
            list.Add(string.Empty);
        }
    }

    /// <summary>
    /// The new value of a single repetition, with the component/subcomponent write applied inside it.
    /// </summary>
    private static string ComputeRepetitionValue(string existing, Hl7PathRef r, string value, EncodingChars encoding)
    {
        if (r.Component is null)
        {
            return value;
        }

        List<string> components = [.. existing.Split(encoding.Component)];
        Grow(components, r.Component.Value);
        int ci = r.Component.Value - 1;

        if (r.Subcomponent is null)
        {
            components[ci] = value;
        }
        else
        {
            List<string> subs = [.. components[ci].Split(encoding.Subcomponent)];
            Grow(subs, r.Subcomponent.Value);
            subs[r.Subcomponent.Value - 1] = value;
            components[ci] = string.Join(encoding.Subcomponent, subs);
        }

        return string.Join(encoding.Component, components);
    }

    /// <summary>
    /// Splits a token into what precedes its optional trailing <c>[n]</c> and the index itself, which is 1 when
    /// there is no bracket.
    /// </summary>
    /// <remarks>
    /// One reader for both places a path takes an index — the segment (<c>OBX[2]</c>, which occurrence) and the
    /// field (<c>3[2]</c>, which repetition) — so the two cannot disagree about what a well-formed index is. The
    /// bracket must close the token, and the index must be an integer from 1 to <see cref="MaxIndex"/>; either
    /// failing rejects the path.
    /// </remarks>
    private static bool TrySplitIndex(string token, out string head, out int index)
    {
        head = token;
        index = 1;

        int open = token.IndexOf('[', StringComparison.Ordinal);
        if (open < 0)
        {
            return true;
        }

        head = token[..open];
        return token.EndsWith(']')
            && int.TryParse(token[(open + 1)..^1], out index)
            && IsIndex(index);
    }

    /// <summary>
    /// Splits a field token into its number and its optional <c>[n]</c> repetition index, e.g. <c>3[2]</c>.
    /// </summary>
    /// <remarks>
    /// Repetition is a property of the field — a component does not repeat — so a component token takes no index.
    /// An absent index means the first repetition.
    /// </remarks>
    private static bool TryParseFieldWithRepetition(string token, out int field, out int repetition)
    {
        field = 0;

        // A '[' at position 0 leaves an empty head, which the number parse below is what rejects.
        return TrySplitIndex(token, out string number, out repetition)
            && int.TryParse(number, out field)
            && IsIndex(field);
    }

    #endregion

    #region Public Interface

    public static bool TryParse(string path, out Hl7PathRef result)
    {
        result = default;
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string[] parts = path.Split('.');
        if (parts.Length is < 2 or > 4)
        {
            return false;
        }

        if (!TrySplitIndex(parts[0].Trim(), out string segmentToken, out int occurrence))
        {
            return false;
        }

        string segment = segmentToken.ToUpperInvariant();
        if (segment.Length is < 2 or > 4)
        {
            return false;
        }

        if (!TryParseFieldWithRepetition(parts[1], out int field, out int repetition))
        {
            return false;
        }

        int? component = null, subcomponent = null;
        if (parts.Length >= 3)
        {
            if (!int.TryParse(parts[2], out int c) || !IsIndex(c))
            {
                return false;
            }

            component = c;
        }
        if (parts.Length == 4)
        {
            if (!int.TryParse(parts[3], out int s) || !IsIndex(s))
            {
                return false;
            }

            subcomponent = s;
        }
        result = new Hl7PathRef(segment, field, repetition, component, subcomponent, occurrence);
        return true;
    }

    /// <summary>
    /// Resolve the value at a path, or null if the segment occurrence/field/component is absent.
    /// </summary>
    public static string? Get(ParsedMessage msg, Hl7PathRef r)
    {
        string[]? fields = msg.Segment(r.Segment, r.SegmentOccurrence);
        if (fields is null || r.Field >= fields.Length)
        {
            return null;
        }

        // Repetitions split before components, always — via SegmentFields, which owns that split for
        // ParsedMessage too, so the two cannot disagree about the order. Absence stays null here rather than the
        // empty string that helper returns: this contract distinguishes "no such path" from "present but blank",
        // and callers rely on it.
        if (r.Repetition > fields[r.Field].Split(msg.Encoding.Repetition).Length)
        {
            return null;
        }

        string repetition = SegmentFields.RepetitionOf(fields[r.Field], r.Repetition, msg.Encoding);
        if (r.Component is null)
        {
            return repetition;
        }

        string[] components = repetition.Split(msg.Encoding.Component);
        int ci = r.Component.Value - 1;
        if (ci >= components.Length)
        {
            return null;
        }

        string component = components[ci];
        if (r.Subcomponent is null)
        {
            return component;
        }

        string[] subs = component.Split(msg.Encoding.Subcomponent);
        int si = r.Subcomponent.Value - 1;
        return si < subs.Length ? subs[si] : null;
    }

    /// <summary>
    /// Compute the new raw field string with <paramref name="value"/> set at the path's component/subcomponent level.
    /// </summary>
    /// <remarks>
    /// <b>Only the addressed repetition is touched; the rest are rejoined unchanged.</b> Splitting on the component
    /// separator alone silently discards every repetition after the first — substituting a patient identifier
    /// deletes the others from the message being replayed, and the result still parses and still sends.
    /// </remarks>
    public static string ComputeFieldValue(string? existingField, Hl7PathRef r, string value, EncodingChars encoding)
    {
        List<string> repetitions = [.. (existingField ?? string.Empty).Split(encoding.Repetition)];
        Grow(repetitions, r.Repetition);
        int ri = r.Repetition - 1;

        repetitions[ri] = ComputeRepetitionValue(repetitions[ri], r, value, encoding);
        return string.Join(encoding.Repetition, repetitions);
    }

    #endregion
}
