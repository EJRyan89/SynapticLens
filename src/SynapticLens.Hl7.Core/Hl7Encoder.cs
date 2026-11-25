using System.Text;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core;

/// <summary>
/// Re-encodes a <see cref="ParsedMessage"/> back to pipe-delimited text/bytes, delimiter-aware.
/// </summary>
public class Hl7Encoder
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    private static List<(string, string[])> FlattenDictionary(IReadOnlyDictionary<string, List<string[]>> segments)
    {
        List<(string, string[])> list = [];
        foreach ((string id, List<string[]> occ) in segments)
        {
            foreach (string[] fields in occ)
            {
                list.Add((id, fields));
            }
        }

        return list;
    }

    #endregion

    #region Public Interface

    /// <summary>
    /// Segment terminator. HL7 uses carriage return.
    /// </summary>
    public char SegmentTerminator { get; init; } = '\r';

    public string Encode(ParsedMessage msg)
    {
        EncodingChars encoding = msg.Encoding;
        StringBuilder sb = new();
        IReadOnlyList<(string Id, string[] Fields)> segments = msg.OrderedSegments.Count > 0
            ? msg.OrderedSegments
            : FlattenDictionary(msg.Segments);

        foreach ((string id, string[] fields) in segments)
        {
            if (id == Hl7Segments.Msh)
            {
                // fields = ["MSH","|","^~\&", f3, ...]; emit the token as read + sep + encChars + sep + f3...
                // The token, not the id: a later line read as an MSH may have been written "MSHX", and a line with
                // no separator at all parses to the token alone.
                sb.Append(fields[0]);
                if (fields.Length > 1)
                {
                    sb.Append(encoding.Field).AppendJoin(encoding.Field, fields.Skip(2));
                }
            }
            else
            {
                sb.Append(string.Join(encoding.Field, fields));
            }
            sb.Append(SegmentTerminator);
        }
        return sb.ToString();
    }

    public byte[] EncodeBytes(ParsedMessage msg)
        => Encoding.UTF8.GetBytes(Encode(msg));

    #endregion
}
