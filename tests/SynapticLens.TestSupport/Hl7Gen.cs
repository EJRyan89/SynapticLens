using System.Globalization;
using System.Text;
using CsCheck;

namespace SynapticLens.TestSupport;

/// <summary>
/// Generators for HL7 v2 input: well-formed messages under any legal delimiter set, and the same messages damaged
/// in the ways a peer or a file actually damages them.
/// </summary>
/// <remarks>
/// Two families, for two kinds of property. <see cref="WellFormed"/> is for what must be <em>preserved</em> — a
/// round trip, a count — and so never emits anything the contract excludes (a line under three characters, an
/// empty line, a delimiter inside a value). <see cref="Mutated"/> and the arbitrary-text generators are for what
/// must merely <em>survive</em>: nothing thrown, nothing hung, a clean answer.
/// <para>
/// Everything here produces strings and bytes and references no HL7 library type, so the support project stays
/// below <c>Hl7.Core</c>; the segment ids are written out rather than borrowed from <c>Hl7Segments</c> for the same
/// reason, and because a generator that shares the parser's constants would share its mistakes.
/// </para>
/// </remarks>
public static class Hl7Gen
{
    #region Non-Public Data Members

    // Printable, non-alphanumeric ASCII: every character HL7 permits as a delimiter that a generated value will
    // never contain by accident. Carriage return and line feed are segment terminators and cannot be delimiters.
    private const string DelimiterPool = "|^~\\&#!$%*+/:;=?@_`{}";

    private static readonly string[] SegmentIds =
    [
        "EVN", "PID", "PD1", "NK1", "PV1", "PV2", "OBR", "OBX", "NTE", "ORC", "PRT", "MSA", "ERR", "QPD", "RCP",
        "QAK", "TQ1", "SPM", "AL1", "DG1", "MRG", "TXA", "ZXT", "ZZ9",
    ];

    private static readonly string[] MessageTypes =
    [
        "ADT^A01", "ADT^A01^ADT_A01", "ADT^A28^ADT_A05", "ORU^R01", "ORU^R01^ORU_R01", "ORU^R40^ORU_R40",
        "ORA^R41^ORA_R41", "QBP^Q22^QBP_Q21", "RSP^K22^RSP_K21", "ACK", "ACK^R01^ACK", "RGV^O15^RGV_O15", "",
    ];

    private static readonly string[] Versions = ["2.3", "2.5", "2.5.1", "2.6", "2.7", "", "9.9"];

    private static readonly string[] AckConditions = ["AL", "NE", "ER", "SU", "", "XX"];

    /// <summary>
    /// Timestamps no well-behaved sender writes and a parser must still answer for.
    /// </summary>
    private static readonly string[] TimestampEdges =
    [
        "20240101+9999", "20240101-9999", "20240101+1500", "20240101-1300", "20240101+0160", "20240101+-100",
        "2024+-100", "00010101+0100", "00010101000000+1400", "99991231235959-1400", "99991231235959-0001",
        "20240101120000.1234+0000", "20240101120000.+0000", "2024010112000", "202401011200000", "2024-01-01",
        "+0000", "-", "+", "20241301", "20240230", "2024013", "0000", "20240101246000", "20240101120000^S",
        "20240101120000.", ".5", "1", "20240101 +0000", "２０２４", "20240101+٠٠٠٠",
    ];

    private static readonly string[] NastyFragments =
    [
        "\r", "\n", "\r\n", "\r\r", "\0", "\u000B", "\u001C", "\u001C\r", "|", "^", "~", "\\", "&", "MSH", "MSH|",
        "MSH|^~\\&|", "\rMSH|^~\\&|A|B|C|D|20240101||ACK|1|P|2.6\r", "MSH^", "�", "\uD800", "\uDC00", "😀",
        "999999999999999999999999999999", "-1", "+9999", "..", "^^^^^^^^", "~~~~~~~~", "&&&&", "\\X0D0A\\", "\\",
        "\\F\\", "\\.br\\", "\\H\\", "\\Z\\", "\\X\\", "\\XZZ\\", "OBX|1|NM|", "MSA|AA|", "\t", " ",
    ];

    private static string Without(string text, string excluded)
        => text.IndexOfAny(excluded.ToCharArray()) < 0
            ? text
            : new string([.. text.Where(c => !excluded.Contains(c, StringComparison.Ordinal))]);

    private static Gen<string> Leaf(Delimiters d)
    {
        string forbidden = $"{d.Field}{d.Component}{d.Repetition}{d.Subcomponent}\r\n";
        char e = d.Escape;
        return Gen.Frequency(
                (8, Gen.String[Gen.Char.AlphaNumeric, 0, 12]),
                (2, Gen.String[Gen.Char[" .-,'()éüßñ中文ΩЖ"], 0, 8]),
                (2, Gen.OneOf(
                    $"{e}F{e}", $"{e}S{e}", $"{e}T{e}", $"{e}R{e}", $"{e}E{e}", $"{e}X0D0A{e}", $"{e}.br{e}",
                    $"{e}H{e}", $"{e}N{e}", $"{e}Cxxyy{e}", $"a{e}", $"{e}")),
                (1, Gen.OneOf("MSH", "xMSH", "MSA", "AA", "AE", "AR")),
                (1, Gen.OneOf("😀", "𝔸𝔹", " ", "​")),
                (1, Timestamp),
                (1, Gen.String[Gen.Char.AlphaNumeric, 300, 3000]))
            .Select(text => Without(text, forbidden));
    }

    private static Gen<string> Joined(Gen<string> part, char separator, int max)
        => Gen.Frequency((4, Gen.Int[1, 1]), (1, Gen.Int[2, max]))
            .SelectMany(n => part.Array[n])
            .Select(parts => string.Join(separator, parts));

    private static Gen<string> FieldValue(Delimiters d)
    {
        Gen<string> subcomponent = Leaf(d);
        Gen<string> component = Joined(subcomponent, d.Subcomponent, 3);
        Gen<string> repetition = Joined(component, d.Component, 5);
        return Gen.Frequency((2, Gen.Const(string.Empty)), (5, Joined(repetition, d.Repetition, 3)));
    }

    private static Gen<string> SegmentId
        => Gen.Frequency(
            (6, Gen.OneOf(SegmentIds)),
            (1, Gen.String[Gen.Char["ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789"], 3, 3].Where(id => id != "MSH")));

    private static Gen<string> Segment(Delimiters d)
        => Gen.Select(SegmentId, FieldValue(d).Array[0, 14], (id, fields) =>
            fields.Length == 0 ? id : id + d.Field + string.Join(d.Field, fields));

    private static Gen<string> Header(Delimiters d)
    {
        Gen<string> field = FieldValue(d);
        string Component(string value)
            => value.Replace('^', d.Component);
        return Gen.Select(
            Gen.Int[3, 22],
            field.Array[22],
            Timestamp.Select(ts => Without(ts, $"{d.Field}{d.Component}{d.Repetition}{d.Subcomponent}\r\n")),
            Gen.OneOf(MessageTypes),
            Gen.String[Gen.Char.AlphaNumeric, 0, 20],
            Gen.OneOf(Versions),
            Gen.OneOf(AckConditions).Array[2],
            (last, fields, ts, type, control, version, ack) =>
            {
                StringBuilder line = new StringBuilder("MSH").Append(d.Field).Append(d.EncodingCharacters);
                for (int n = 3; n <= last; n++)
                {
                    string value = n switch
                    {
                        7 => ts,
                        9 => Component(type),
                        10 => control,
                        11 => "P",
                        12 => version,
                        15 => ack[0],
                        16 => ack[1],
                        _ => fields[n - 1],
                    };
                    line.Append(d.Field).Append(value);
                }

                return line.ToString();
            });
    }

    private static string Apply(string text, Mutation m)
    {
        int At(double fraction)
            => text.Length == 0 ? 0 : (int)(fraction * text.Length) % (text.Length + 1);
        int from = At(m.At);
        int to = Math.Max(from, At(m.To));
        return m.Kind switch
        {
            MutationKind.Delete => text.Remove(from, Math.Min(to - from + 1, text.Length - from)),
            MutationKind.Insert => text.Insert(from, m.Payload),
            MutationKind.Truncate => text[..from],
            MutationKind.Duplicate => text.Insert(to, text[from..to]),
            MutationKind.Replace => text[..from] + m.Payload + text[to..],
            MutationKind.SwapLines => SwapLines(text, m),
            _ => text,
        };
    }

    private static string SwapLines(string text, Mutation m)
    {
        string[] lines = text.Split('\r');
        int a = (int)(m.At * lines.Length) % lines.Length;
        int b = (int)(m.To * lines.Length) % lines.Length;
        (lines[a], lines[b]) = (lines[b], lines[a]);
        return string.Join('\r', lines);
    }

    private static Gen<Mutation> Damage
        => Gen.Select(
            Gen.Enum<MutationKind>(),
            Gen.Double[0, 1],
            Gen.Double[0, 1],
            Gen.Frequency(
                (4, Gen.OneOf(NastyFragments)),
                (1, Timestamp),
                (1, Gen.String[Gen.Char.AlphaNumeric, 1000, 20_000]),
                (2, Gen.String[Gen.Char, 0, 16])),
            (kind, at, to, payload) => new Mutation(kind, at, to, payload));

    #endregion

    #region Public Interface

    /// <summary>
    /// The five delimiters one message is written with.
    /// </summary>
    public sealed record Delimiters(char Field, char Component, char Repetition, char Escape, char Subcomponent)
    {
        /// <summary>
        /// MSH-2 as written: component, repetition, escape, subcomponent.
        /// </summary>
        public string EncodingCharacters
            => $"{Component}{Repetition}{Escape}{Subcomponent}";

        /// <summary>
        /// The delimiters nearly every sender uses.
        /// </summary>
        public static Delimiters Standard { get; } = new('|', '^', '~', '\\', '&');
    }

    /// <summary>
    /// How a message is damaged: what is done, where (as fractions of its length), and with what.
    /// </summary>
    public enum MutationKind
    {
        Delete,
        Insert,
        Truncate,
        Duplicate,
        Replace,
        SwapLines,
    }

    /// <summary>
    /// One damage to a message; <see cref="MutationKind"/> says which.
    /// </summary>
    public sealed record Mutation(MutationKind Kind, double At, double To, string Payload);

    /// <summary>
    /// A delimiter set: usually the standard one, otherwise any five distinct legal characters.
    /// </summary>
    public static Gen<Delimiters> AnyDelimiters
        => Gen.Frequency(
            (3, Gen.Const(Delimiters.Standard)),
            (2, Gen.Shuffle(DelimiterPool.ToCharArray()).Select(c => new Delimiters(c[0], c[1], c[2], c[3], c[4]))));

    /// <summary>
    /// HL7 timestamps: valid ones at every precision, with and without fraction and offset, plus the edge cases
    /// and junk a sender actually writes.
    /// </summary>
    public static Gen<string> Timestamp
        => Gen.Frequency(
            (4, Gen.Select(
                Gen.Int[1, 9999], Gen.Int[1, 12], Gen.Int[1, 28], Gen.Int[0, 23], Gen.Int[0, 59], Gen.Int[0, 59],
                Gen.Int[1, 6],
                Gen.Select(Gen.Int[0, 2], Gen.Int[-1400, 1400], Gen.Int[0, 9999], Gen.Int[0, 3]),
                (y, mo, d, h, mi, s, precision, extras) =>
                {
                    string full = string.Create(
                        CultureInfo.InvariantCulture, $"{y:0000}{mo:00}{d:00}{h:00}{mi:00}{s:00}");
                    string text = full[..(precision switch { 1 => 4, 2 => 6, 3 => 8, 4 => 10, 5 => 12, _ => 14 })];
                    (int fraction, int offset, int wild, int kind) = extras;
                    if (precision == 6 && fraction > 0)
                    {
                        text += "." + new string('7', fraction * 2);
                    }

                    return kind switch
                    {
                        1 => text + (offset < 0 ? "-" : "+")
                            + string.Create(CultureInfo.InvariantCulture, $"{Math.Abs(offset / 100):00}{Math.Abs(offset % 60):00}"),
                        2 => text + "+" + string.Create(CultureInfo.InvariantCulture, $"{wild:0000}"),
                        _ => text,
                    };
                })),
            (2, Gen.OneOf(TimestampEdges)),
            (1, Gen.String[Gen.Char["0123456789+-. ^"], 0, 24]));

    /// <summary>
    /// A well-formed message under <paramref name="delimiters"/>: an MSH, then segments, each terminated by a
    /// carriage return, with no delimiter inside any value.
    /// </summary>
    public static Gen<string> WellFormedWith(Delimiters delimiters)
        => Gen.Select(Header(delimiters), Segment(delimiters).Array[0, 12], (msh, segments) =>
        {
            StringBuilder message = new StringBuilder(msh).Append('\r');
            foreach (string segment in segments)
            {
                message.Append(segment).Append('\r');
            }

            return message.ToString();
        });

    /// <summary>
    /// A well-formed message under any delimiter set.
    /// </summary>
    public static Gen<string> WellFormed
        => AnyDelimiters.SelectMany(WellFormedWith);

    /// <summary>
    /// Damages each message <paramref name="source"/> yields one to four times: deletion, insertion of framing and
    /// delimiter characters, truncation, duplication, replacement with extreme values, swapped lines.
    /// </summary>
    public static Gen<string> Mutate(Gen<string> source)
        => Gen.Select(source, Damage.Array[1, 4], (text, mutations) => mutations.Aggregate(text, Apply));

    /// <summary>
    /// Well-formed messages under any delimiter set, damaged.
    /// </summary>
    public static Gen<string> Mutated
        => Mutate(WellFormed);

    /// <summary>
    /// Text with no structure at all, over the whole UTF-16 range including lone surrogates.
    /// </summary>
    public static Gen<string> AnyText
        => Gen.Frequency(
            (2, Gen.String[Gen.Char, 0, 200]),
            (2, Gen.String[Gen.Char["MSH|^~\\&\r\n0123456789ABCZ+-.\u000B\u001C"], 0, 200]),
            (1, Gen.String[Gen.Char.AlphaNumeric, 0, 20].Select(tail => "MSH" + tail)));

    /// <summary>
    /// Bytes as a peer might send them: a damaged message's UTF-8 with bytes that are not UTF-8 spliced in, or
    /// noise.
    /// </summary>
    public static Gen<byte[]> AnyBytes
        => Gen.Frequency(
            (3, Gen.Select(
                Mutated,
                Gen.Select(Gen.Double[0, 1], Gen.Byte.Array[1, 6]).Array[0, 4],
                (text, splices) =>
                {
                    List<byte> bytes = [.. Encoding.UTF8.GetBytes(text)];
                    foreach ((double at, byte[] noise) in splices)
                    {
                        bytes.InsertRange((int)(at * bytes.Count), noise);
                    }

                    return bytes.ToArray();
                })),
            (1, Gen.Byte.Array[0, 400]));

    #endregion
}
