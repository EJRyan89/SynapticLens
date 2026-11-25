using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core;

/// <summary>
/// Parses HL7 v2.x pipe-delimited text into <see cref="ParsedMessage"/>s.
/// </summary>
public partial class Hl7Parser
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    private static EncodingChars DetectEncoding(string raw)
    {
        // MSH-1 is the char immediately after "MSH"; MSH-2 is the next up-to-4 encoding chars.
        if (raw.Length < 8 || !raw.StartsWith(Hl7Segments.Msh, StringComparison.Ordinal))
        {
            return EncodingChars.Default;
        }

        // The field separator has to be printable ASCII punctuation. A letter or digit splits the segment ids
        // themselves — "MSA" under 'M' — and anything outside printable ASCII is not a character a sender chose: a
        // space, a control character, or the U+FFFD a corrupted byte decodes to. Read such a header with the
        // defaults instead, so the message is still read and still answerable.
        char field = raw[3];
        if (field is < '!' or > '~' || char.IsAsciiLetterOrDigit(field))
        {
            return EncodingChars.Default;
        }

        string rest = raw[4..];
        int encodingEnd = rest.IndexOf(field);
        string encodingCharacters = encodingEnd >= 0 ? rest[..encodingEnd] : rest[..Math.Min(4, rest.Length)];
        char component = encodingCharacters.Length > 0 ? encodingCharacters[0] : '^';
        char repetition = encodingCharacters.Length > 1 ? encodingCharacters[1] : '~';
        char escape = encodingCharacters.Length > 2 ? encodingCharacters[2] : '\\';
        char subcomponent = encodingCharacters.Length > 3 ? encodingCharacters[3] : '&';
        return new EncodingChars(field, component, repetition, escape, subcomponent);
    }

    private static (DateTimeOffset?, TimeSpan?) ExtractEndAndDuration(
        IReadOnlyDictionary<string, List<string[]>> segments, DateTimeOffset start, EncodingChars encoding)
    {
        string? endRaw = null;
        if (segments.TryGetValue(Hl7Segments.Obr, out List<string[]>? obr) && obr.Count > 0)
        {
            endRaw = FieldComponent(FieldAt(obr[0], 8), 1, encoding);
        }

        endRaw ??= segments.TryGetValue(Hl7Segments.Evn, out List<string[]>? evn) && evn.Count > 0 ? FieldComponent(FieldAt(evn[0], 6), 1, encoding) : null;
        endRaw ??= segments.TryGetValue(Hl7Segments.Txa, out List<string[]>? txa) && txa.Count > 0 ? FieldComponent(FieldAt(txa[0], 7), 1, encoding) : null;

        DateTimeOffset? end = ParseTs(endRaw);
        if (end is null || start == DateTimeOffset.MinValue)
        {
            return (end, null);
        }

        return (end, end.Value - start);
    }

    private static string? FieldAt(string[]? fields, int n)
        => fields is not null && n < fields.Length && !string.IsNullOrEmpty(fields[n]) ? fields[n] : null;

    private static string? FieldComponent(string? field, int component, EncodingChars encoding)
    {
        if (string.IsNullOrEmpty(field))
        {
            return null;
        }

        string[] components = field.Split(encoding.Component);
        return component - 1 < components.Length ? components[component - 1] : null;
    }

    /// <summary>
    /// Reads a <c>+HHMM</c> / <c>-HHMM</c> timezone suffix: a sign, then exactly four ASCII digits, within the
    /// ±14:00 a <see cref="DateTimeOffset"/> can hold, and with minutes under sixty.
    /// </summary>
    private static bool TryParseOffset(ReadOnlySpan<char> suffix, out TimeSpan offset)
    {
        offset = TimeSpan.Zero;
        if (suffix.Length != 5 || !char.IsAsciiDigit(suffix[1]) || !char.IsAsciiDigit(suffix[2])
            || !char.IsAsciiDigit(suffix[3]) || !char.IsAsciiDigit(suffix[4]))
        {
            return false;
        }

        int hours = ((suffix[1] - '0') * 10) + (suffix[2] - '0');
        int minutes = ((suffix[3] - '0') * 10) + (suffix[4] - '0');
        TimeSpan magnitude = new(hours, minutes, 0);
        if (minutes >= 60 || magnitude > TimeSpan.FromHours(14))
        {
            return false;
        }

        offset = suffix[0] == '-' ? -magnitude : magnitude;
        return true;
    }

    // A message starts where a segment does: at the start of the text or straight after a segment terminator.
    // Unanchored, a value ending in "MSH" followed by a field separator would start a message mid-segment.
    [GeneratedRegex(@"(?<=^|\r)(?=MSH\|)")]
    private static partial Regex MshSplit();

    #endregion

    #region Public Interface

    /// <summary>
    /// Split a file/stream of concatenated messages on each MSH and parse each.
    /// </summary>
    public IReadOnlyList<ParsedMessage> ParseFile(string content)
    {
        if (string.IsNullOrEmpty(content))
        {
            return [];
        }

        // Normalize line endings to \r, then split into messages at each MSH at a segment boundary.
        string normalized = content.Replace("\r\n", "\r").Replace('\n', '\r');
        List<string> chunks = [.. MshSplit().Split(normalized).Where(c => c.StartsWith(Hl7Segments.Msh, StringComparison.Ordinal))];

        List<ParsedMessage> result = new(chunks.Count);
        for (int i = 0; i < chunks.Count; i++)
        {
            result.Add(Parse(chunks[i].Trim('\r'), i));
        }

        return result;
    }

    /// <summary>
    /// Parse a single message (no MSH-splitting).
    /// </summary>
    public ParsedMessage Parse(string raw, int index = 0)
    {
        EncodingChars encoding = DetectEncoding(raw);
        Dictionary<string, List<string[]>> segments = new(StringComparer.Ordinal);
        List<(string, string[])> ordered = [];

        foreach (string line in raw.Split('\r', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Length < 3)
            {
                continue;
            }

            string id = line[..3];
            string[] fields;
            if (id == Hl7Segments.Msh)
            {
                // "MSH|^~\&|A|B" -> tokens ["MSH","^~\&","A","B"]; insert the field separator as field 1
                // so MSH-N aligns to index N (MSH-1 = "|", MSH-2 = "^~\&"). A line with no separator at all has no
                // MSH-1 to insert, and inventing one would re-encode it with a separator it never had.
                string[] tokens = line.Split(encoding.Field);
                fields = tokens.Length == 1 ? tokens : [tokens[0], encoding.Field.ToString(), .. tokens.Skip(1)];
            }
            else
            {
                fields = line.Split(encoding.Field);
            }

            if (!segments.TryGetValue(id, out List<string[]>? occ))
            {
                segments[id] = occ = [];
            }

            occ.Add(fields);
            ordered.Add((id, fields));
        }

        string[]? msh = segments.TryGetValue(Hl7Segments.Msh, out List<string[]>? m) && m.Count > 0 ? m[0] : null;
        string msgType = FieldAt(msh, 9) ?? string.Empty;
        DateTimeOffset startTime = ParseTs(FieldComponent(FieldAt(msh, 7), 1, encoding)) ?? DateTimeOffset.MinValue;
        (DateTimeOffset? endTime, TimeSpan? duration) = ExtractEndAndDuration(segments, startTime, encoding);

        return new ParsedMessage(
            index, raw, segments, msgType, startTime, endTime, duration,
            Encoding.UTF8.GetByteCount(raw))
        {
            Encoding = encoding,
            OrderedSegments = ordered
        };
    }

    /// <summary>
    /// Parse an HL7 TS value (YYYY[MM[DD[HH[MM[SS[.S+]]]]]][+/-ZZZZ]). Returns null if unparseable.
    /// </summary>
    public static DateTimeOffset? ParseTs(string? ts)
    {
        if (string.IsNullOrWhiteSpace(ts))
        {
            return null;
        }

        ts = ts.Trim();

        // Optional timezone suffix +/-HHMM. A suffix that is present but not an offset makes the whole value
        // unreadable rather than silently UTC: reading "+0160" as an hour and a minute, or dropping it, would
        // report an instant the sender never wrote.
        TimeSpan offset = TimeSpan.Zero;
        int signIdx = ts.IndexOfAny(['+', '-'], 1);
        if (signIdx > 0)
        {
            if (!TryParseOffset(ts.AsSpan(signIdx), out offset))
            {
                return null;
            }

            ts = ts[..signIdx];
        }

        int dot = ts.IndexOf('.');
        if (dot >= 0)
        {
            ts = ts[..dot]; // drop fractional seconds for simplicity
        }

        string[] formats = ["yyyyMMddHHmmss", "yyyyMMddHHmm", "yyyyMMddHH", "yyyyMMdd", "yyyyMM", "yyyy"];
        if (!DateTime.TryParseExact(ts, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dt))
        {
            return null;
        }

        // A legal offset can still carry the instant past either end of what DateTimeOffset represents
        // ("00010101+0100" is before year 1 in UTC); that is as unreadable as a malformed value.
        long utcTicks = dt.Ticks - offset.Ticks;
        return utcTicks < DateTime.MinValue.Ticks || utcTicks > DateTime.MaxValue.Ticks
            ? null
            : new DateTimeOffset(dt, offset);
    }

    #endregion
}
