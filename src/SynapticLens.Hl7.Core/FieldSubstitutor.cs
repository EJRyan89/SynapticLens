using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core;

/// <summary>
/// Applies <see cref="FieldSubstitution"/>s to a message set and re-encodes.
/// </summary>
/// <remarks>
/// Lives here rather than in a domain because it has two consumers that never reference each other: the
/// Simulator applies substitutions at instance-creation time, so replay needs no runtime string manipulation,
/// and the Generator applies them to a freshly synthesized set. The part worth having once is the repetition
/// handling in <see cref="Hl7Path.ComputeFieldValue"/> — a writer that gets it wrong silently discards every
/// repetition after the first — so a second copy of this orchestration is the last thing wanted.
/// A path whose segment is absent in a given message is skipped there, reported as a
/// <see cref="SubstitutionWarning"/>.
/// </remarks>
public class FieldSubstitutor
{
    #region Non-Public Data Members

    private readonly Hl7Parser _parser = new();
    private readonly Hl7Encoder _encoder = new();

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// Where the <paramref name="occurrence"/>th segment with id <paramref name="id"/> sits in the ordered list,
    /// or -1 when the message carries fewer — counted as <c>ParsedMessage.Segment</c> counts them.
    /// </summary>
    private static int IndexOfOccurrence(List<(string Id, string[] Fields)> ordered, string id, int occurrence)
    {
        int seen = 0;
        for (int i = 0; i < ordered.Count; i++)
        {
            if (ordered[i].Id == id && ++seen == occurrence)
            {
                return i;
            }
        }

        return -1;
    }

    #endregion

    #region Public Interface

    public (IReadOnlyList<ParsedMessage> Messages, IReadOnlyList<SubstitutionWarning> Warnings) Apply(
        IReadOnlyList<ParsedMessage> messages, IReadOnlyList<FieldSubstitution> substitutions)
    {
        if (substitutions.Count == 0)
        {
            return (messages, Array.Empty<SubstitutionWarning>());
        }

        List<ParsedMessage> outMessages = new(messages.Count);
        List<SubstitutionWarning> warnings = [];

        foreach (ParsedMessage msg in messages)
        {
            // Clone ordered segments (clone each field array so the source template is untouched).
            List<(string Id, string[])> ordered = [.. msg.OrderedSegments.Select(s => (s.Id, (string[])s.Fields.Clone()))];
            bool changed = false;

            foreach (FieldSubstitution substitution in substitutions)
            {
                if (!Hl7Path.TryParse(substitution.Path, out Hl7PathRef r))
                {
                    warnings.Add(new SubstitutionWarning(msg.Index, substitution.Path, "Invalid substitution path."));
                    continue;
                }

                int segIndex = IndexOfOccurrence(ordered, r.Segment, r.SegmentOccurrence);
                if (segIndex < 0)
                {
                    // Named as the path named it: "OBX not present" would be false of a message carrying two.
                    string named = r.SegmentOccurrence == 1 ? r.Segment : $"{r.Segment}[{r.SegmentOccurrence}]";
                    warnings.Add(new SubstitutionWarning(msg.Index, substitution.Path, $"Segment {named} not present in message {msg.Index}; skipped."));
                    continue;
                }

                string[] fields = ordered[segIndex].Item2;
                if (r.Field >= fields.Length)
                {
                    string[] grown = new string[r.Field + 1];
                    Array.Copy(fields, grown, fields.Length);
                    for (int i = fields.Length; i < grown.Length; i++)
                    {
                        grown[i] = string.Empty;
                    }

                    fields = grown;
                }

                fields[r.Field] = Hl7Path.ComputeFieldValue(fields[r.Field], r, substitution.Value, msg.Encoding);
                ordered[segIndex] = (ordered[segIndex].Id, fields);
                changed = true;
            }

            if (!changed)
            {
                outMessages.Add(msg);
                continue;
            }

            string raw = _encoder.Encode(msg with { OrderedSegments = ordered });
            outMessages.Add(_parser.Parse(raw.Trim('\r'), msg.Index));
        }

        return (outMessages, warnings);
    }

    #endregion
}
