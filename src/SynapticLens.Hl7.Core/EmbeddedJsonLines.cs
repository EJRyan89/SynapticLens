using System.Reflection;
using System.Text.Json;

namespace SynapticLens.Hl7.Core;

/// <summary>
/// Reads the JSON Lines resources this library embeds: one record per line, deserialized.
/// </summary>
/// <remarks>
/// <para>
/// One reader for every such resource — the HL7 segment, data type, structure and code tables of each edition,
/// and the MDC term set — rather than a loop apiece. They differ only in their record shape, and a blank line and
/// a line deserializing to nothing are the same failure in each. Two copies of the loop had diverged in exactly
/// the way that matters: only one of them was tested.
/// </para>
/// <para>
/// The HL7 tables come through <see cref="ReadLines{T}"/> rather than <see cref="Read{T}"/>, because they may be
/// read from a folder instead of the assembly and a missing one is an absent edition rather than an error — see
/// <see cref="Hl7Definitions.Resolve"/>.
/// </para>
/// <para>
/// <see cref="IheMessageProfiles"/> does not read through this, deliberately. Its resources are whole JSON
/// documents rather than lines, and it enumerates them from the assembly's own manifest, so a missing-resource
/// path does not exist there to share.
/// </para>
/// </remarks>
internal static class EmbeddedJsonLines
{
    #region Non-Public Data Members

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// Every line of one embedded JSON Lines resource, deserialized.
    /// </summary>
    /// <param name="resourceName">The manifest name of a resource embedded in this assembly.</param>
    /// <returns>One deserialized record per non-blank line, in order.</returns>
    /// <exception cref="InvalidOperationException">
    /// The resource is not embedded, or one of its lines deserializes to nothing.
    /// </exception>
    internal static IEnumerable<T> Read<T>(string resourceName)
    {
        using Stream stream = typeof(EmbeddedJsonLines).GetTypeInfo().Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Embedded resource '{resourceName}' is missing.");
        using StreamReader reader = new(stream);

        return ReadLines<T>(reader, resourceName);
    }

    /// <summary>
    /// Deserializes one JSON Lines source: one record per line, blank lines skipped.
    /// </summary>
    /// <remarks>
    /// Separate from <see cref="Read{T}"/> so its failure paths can be exercised. Both are unreachable through a
    /// resource: the files it reads are generated, committed and carry no blank or null line, so a test driving
    /// them proves only that today's files parse. What has to be pinned is what this does with a file that is not
    /// like them — which is the state a re-import writes on a bad day.
    /// <para>
    /// The list is built rather than yielded, so <see cref="Read{T}"/> has consumed the reader before disposing
    /// the stream it wraps. Made lazy, every caller would read from a closed stream.
    /// </para>
    /// </remarks>
    /// <param name="reader">The source to read to its end.</param>
    /// <param name="source">The source's name, for the failure message.</param>
    /// <returns>One deserialized record per non-blank line, in order.</returns>
    internal static IEnumerable<T> ReadLines<T>(TextReader reader, string source)
    {
        List<T> records = [];
        while (reader.ReadLine() is string line)
        {
            if (line.Length == 0)
            {
                continue;
            }

            records.Add(JsonSerializer.Deserialize<T>(line)
                ?? throw new InvalidOperationException($"Malformed line in '{source}': {line}"));
        }

        return records;
    }

    #endregion

    #region Public Interface

    #endregion
}
