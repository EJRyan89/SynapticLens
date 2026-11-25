using System.Collections.Frozen;
using System.IO.Abstractions;
using System.Reflection;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core;

/// <summary>
/// One field of a segment, or one component of a data type, as the standard's own attribute table states it.
/// </summary>
/// <param name="Position">The 1-based position — <c>SEQ</c> in the published table.</param>
/// <param name="MaxLength">
/// The maximum length the table states, or null where it states none. Null is "not claimed" rather than
/// "unbounded": a rule reading this must stand down rather than assume a limit.
/// </param>
/// <param name="DataType">The data type id, e.g. <c>XPN</c>; null for a position the standard reserves.</param>
/// <param name="Optionality">HL7's usage code — <c>R</c>, <c>O</c>, <c>C</c>, <c>B</c>, <c>W</c>, <c>X</c>.</param>
/// <param name="Repeats">Whether the table marks the position repeatable.</param>
/// <param name="MaxRepeats">
/// The bound the table states on a repeating position — <c>Y/3</c> means at most three — or null where it
/// states <c>Y</c> alone. 34 elements carry one in v2.5.1 and 35 in v2.6, so null is overwhelmingly the answer
/// and means "repeats without a stated limit" rather than "does not repeat", which <paramref name="Repeats"/>
/// says.
/// </param>
/// <param name="Table">The HL7 table number bound to it, zero-padded to four digits, or null.</param>
/// <param name="Name">The element or component name.</param>
/// <param name="Reserved">
/// True for a position the standard holds back rather than defines — <c>OBX-20</c> to <c>OBX-22</c> are
/// "Reserved for harmonization with V2.6". Present so positions stay contiguous, and carrying no attributes.
/// </param>
public sealed record Hl7ElementDefinition(
    int Position,
    int? MaxLength,
    string? DataType,
    string Optionality,
    bool Repeats,
    int? MaxRepeats,
    string? Table,
    string Name,
    bool Reserved);

/// <summary>
/// One HL7-defined code table: the values it lists, and the ranges it states instead of listing.
/// </summary>
/// <remarks>
/// <strong>A few tables state a shape rather than a list</strong>, and reading those literally is what a set alone cannot
/// express. HL7 Table 0396 gives <c>99zzz or L</c> for a local coding system and <c>ISOnnnn</c> for an ISO one;
/// Table 0203 gives <c>NNxxx</c> for a national person identifier. Held as a literal, <c>99zzz or L</c> is a
/// code nobody sends and every sender of <c>99ABC</c> — which the standard explicitly permits — is reported.
/// <para>
/// So membership is asked through <see cref="Permits"/> rather than by reaching for the set: a value is in the
/// table if it is listed <em>or</em> matches a range the table states. The patterns come from the import, which
/// carries the citation for each and refuses a range it has not sourced rather than guessing.
/// </para>
/// </remarks>
/// <param name="Codes">The values the table lists literally.</param>
/// <param name="Patterns">The ranges it states, already anchored.</param>
public sealed record Hl7CodeTable(IReadOnlySet<string> Codes, IReadOnlyList<Regex> Patterns)
{
    #region Public Interface

    /// <summary>
    /// Whether the table permits <paramref name="value"/>, by listing it or by stating a range it matches.
    /// </summary>
    public bool Permits(string value)
        => Codes.Contains(value) || Patterns.Any(pattern => pattern.IsMatch(value));

    #endregion
}

/// <summary>
/// The HL7 segment, data-type, message-structure and code tables of each edition: what each field is called, how
/// long it may be, what type it carries, whether it repeats, which HL7 table binds it, and what that table permits.
/// </summary>
/// <remarks>
/// Generated from the published standard by <c>app/scripts/import-hl7-tables.mjs</c>; see
/// <c>Resources/hl7-v251-tables.provenance.md</c> for an edition, its hashes and what was excluded.
/// <para>
/// <strong>The source of this data is not in the repository and must not be.</strong> HL7's no-cost licence
/// forbids redistribution — see the HL7 row in <c>standards/README.md</c>, which also records why the extracted
/// tables are nonetheless embedded, and what removing them involves. Re-running the import needs your own
/// licensed copy.
/// </para>
/// <para>
/// <strong>Where the tables come from is a seam.</strong> <see cref="Default"/> is the assembly's own resources
/// unless <see cref="DirectoryVariable"/> names a folder holding the same files, which then replaces them
/// outright. Anything that must not depend on the process's configuration — a test, above all — builds its own
/// set with <see cref="Resolve"/> or takes <see cref="Empty"/>, and hands it to whatever reads it.
/// </para>
/// <para>
/// Absence means <em>not claimed</em> throughout, never <em>unconstrained</em>: a segment this does not know,
/// or a field whose length the table leaves blank, must leave a rule silent rather than let it invent a verdict.
/// That is the same discipline <see cref="Hl7MessageStructures"/> keeps for an unsourced message structure. An
/// edition that is absent altogether is the same answer at a larger scale, and <see cref="HasEdition"/> is how a
/// rule asks it — because a rule that needs the <em>complete</em> list, as the segment-id rule does, cannot tell
/// "absent" from "not in the list" by looking.
/// </para>
/// </remarks>
public sealed class Hl7Definitions
{
    #region Non-Public Data Members

    /// <summary>
    /// The resource slug for each version. Each edition is served from its <em>own</em> tables and no other —
    /// there is deliberately no fallback between them, because one edition answering for another is precisely
    /// what invalidated the first attempt at a length rule.
    /// </summary>
    private static readonly FrozenDictionary<Hl7Version, string> SlugByVersion =
        new Dictionary<Hl7Version, string>
        {
            [Hl7Version.V251] = "v251",
            [Hl7Version.V26] = "v26",
        }.ToFrozenDictionary();

    /// <summary>
    /// The four tables one edition is made of, as the file-name suffix each carries.
    /// </summary>
    private static readonly string[] TableKinds = ["segments", "datatypes", "structures", "codes"];

    /// <summary>
    /// The manifest prefix every embedded resource in this set shares.
    /// </summary>
    private const string Prefix = "SynapticLens.Hl7.Core.Resources.";

    /// <summary>
    /// The process-wide set, resolved once from the environment on first use — most callers never ask.
    /// </summary>
    private static readonly Lazy<Hl7Definitions> DefaultSet =
        new(() => Resolve(Environment.GetEnvironmentVariable(DirectoryVariable), new FileSystem()));

    private readonly FrozenDictionary<Hl7Version, Edition> _editions;

    #endregion

    #region Non-Public Properties/Methods

    private Hl7Definitions(FrozenDictionary<Hl7Version, Edition> editions)
        => _editions = editions;

    /// <summary>
    /// The shape of one line of either embedded resource.
    /// </summary>
    private sealed record TableRecord(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("fields")] IReadOnlyList<ElementRecord>? Fields,
        [property: JsonPropertyName("components")] IReadOnlyList<ElementRecord>? Components);

    private sealed record ElementRecord(
        [property: JsonPropertyName("seq")] int Seq,
        [property: JsonPropertyName("len")] int? Len,
        [property: JsonPropertyName("dt")] string? Dt,
        [property: JsonPropertyName("opt")] string? Opt,
        [property: JsonPropertyName("repeats")] bool Repeats,
        [property: JsonPropertyName("maxRepeats")] int? MaxRepeats,
        [property: JsonPropertyName("table")] string? Table,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("reserved")] bool Reserved);

    private static Hl7ElementDefinition ToDefinition(ElementRecord record)
        => new(
            record.Seq,
            record.Len,
            record.Dt,
            record.Opt ?? string.Empty,
            record.Repeats,
            record.MaxRepeats,
            record.Table,
            record.Name,
            record.Reserved);

    /// <summary>
    /// One line of the message-structure resource: which structure carries one <c>CODE^EVENT</c>.
    /// </summary>
    private sealed record StructureRecord(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("structure")] string Structure);

    /// <summary>
    /// One line of the code-table resource: one HL7-defined table and the values it permits.
    /// </summary>
    private sealed record CodeRecord(
        [property: JsonPropertyName("table")] string Table,
        [property: JsonPropertyName("codes")] IReadOnlyList<string> Codes,
        [property: JsonPropertyName("patterns")] IReadOnlyList<string>? Patterns);

    /// <summary>
    /// One edition's tables: segments by id, data types' components by id, Table 0354 inverted, and the
    /// HL7-defined code tables by number.
    /// </summary>
    private sealed record Edition(
        FrozenDictionary<string, Hl7SegmentDefinition> Segments,
        FrozenDictionary<string, FrozenDictionary<int, Hl7ElementDefinition>> Datatypes,
        FrozenDictionary<string, string> Structures,
        FrozenDictionary<string, Hl7CodeTable> Codes);

    /// <summary>
    /// Every edition <paramref name="open"/> can supply, each one whole or not at all.
    /// </summary>
    /// <remarks>
    /// <strong>An edition with some of its files is refused, not loaded in part.</strong> Segments without their
    /// code tables would let <c>Field-Length</c> run while <c>Field-Code</c> silently stood down — a half-loaded
    /// edition reads as a complete one, which is the reason a code table read only in part is dropped whole. An
    /// edition with none of its files is simply absent.
    /// </remarks>
    /// <param name="open">Opens one file by name, or returns null where the source does not hold it.</param>
    /// <param name="where">Names the source, for the failure message.</param>
    private static Hl7Definitions Load(Func<string, TextReader?> open, string where)
    {
        Dictionary<Hl7Version, Edition> editions = [];
        foreach ((Hl7Version version, string slug) in SlugByVersion)
        {
            Dictionary<string, TextReader> readers = [];
            try
            {
                foreach (string file in FileNamesOf(version))
                {
                    if (open(file) is TextReader reader)
                    {
                        readers[file] = reader;
                    }
                }

                if (readers.Count == 0)
                {
                    continue;
                }

                string[] missing = [.. FileNamesOf(version).Where(f => !readers.ContainsKey(f))];
                if (missing.Length > 0)
                {
                    throw new InvalidOperationException(
                        $"HL7 {version.WireValue()}'s tables in {where} are incomplete: "
                        + $"{string.Join(", ", missing)} missing. An edition is loaded whole or not at all.");
                }

                editions[version] = new Edition(
                    LoadSegments(readers[FileName(slug, "segments")], where),
                    LoadDatatypes(readers[FileName(slug, "datatypes")], where),
                    LoadStructures(readers[FileName(slug, "structures")], where),
                    LoadCodes(readers[FileName(slug, "codes")], where));
            }
            finally
            {
                foreach (TextReader reader in readers.Values)
                {
                    reader.Dispose();
                }
            }
        }

        return new Hl7Definitions(editions.ToFrozenDictionary());
    }

    private static string FileName(string slug, string kind)
        => $"hl7-{slug}-{kind}.jsonl";

    private static FrozenDictionary<string, Hl7SegmentDefinition> LoadSegments(TextReader reader, string where)
    {
        Dictionary<string, Hl7SegmentDefinition> segments = new(StringComparer.OrdinalIgnoreCase);
        foreach (TableRecord record in EmbeddedJsonLines.ReadLines<TableRecord>(reader, where))
        {
            segments[record.Id] = new Hl7SegmentDefinition(
                record.Id,
                (record.Fields ?? []).Select(ToDefinition).ToFrozenDictionary(f => f.Position));
        }

        return segments.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    private static FrozenDictionary<string, FrozenDictionary<int, Hl7ElementDefinition>> LoadDatatypes(
        TextReader reader, string where)
    {
        Dictionary<string, FrozenDictionary<int, Hl7ElementDefinition>> datatypes =
            new(StringComparer.OrdinalIgnoreCase);
        foreach (TableRecord record in EmbeddedJsonLines.ReadLines<TableRecord>(reader, where))
        {
            datatypes[record.Id] =
                (record.Components ?? []).Select(ToDefinition).ToFrozenDictionary(c => c.Position);
        }

        return datatypes.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Table 0354 inverted: the message structure carrying each <c>CODE^EVENT</c>.
    /// </summary>
    /// <remarks>
    /// A separate resource from the segment and data type tables because it is a different kind of fact — which
    /// abstract message a trigger event uses, rather than what a segment's fields look like. Read by
    /// <see cref="Hl7MessageStructures"/>, which layers the hand-sourced entries over it.
    /// </remarks>
    private static FrozenDictionary<string, string> LoadStructures(TextReader reader, string where)
        => EmbeddedJsonLines.ReadLines<StructureRecord>(reader, where)
            .ToFrozenDictionary(r => r.Type, r => r.Structure, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The HL7-defined code tables, by their four-digit number.
    /// </summary>
    /// <remarks>
    /// Only the tables the standard itself states values for. A user-defined table's values are site-specific,
    /// so the import never reads one and a rule has nothing to enforce — which is the intended answer, not a
    /// gap. A table absent here is <em>not claimed</em>, exactly as elsewhere in this class.
    /// <para>
    /// A stated range is compiled on the non-backtracking engine, as a profile's format pattern is and for the
    /// same reason: matching is linear in the input, so no range can stall validation and none needs a timeout,
    /// which would make a verdict depend on machine load.
    /// </para>
    /// </remarks>
    private static FrozenDictionary<string, Hl7CodeTable> LoadCodes(TextReader reader, string where)
        => EmbeddedJsonLines.ReadLines<CodeRecord>(reader, where)
            .ToFrozenDictionary(
                r => r.Table,
                r => new Hl7CodeTable(
                    r.Codes.ToFrozenSet(StringComparer.Ordinal),
                    [.. (r.Patterns ?? []).Select(p => new Regex(p, RegexOptions.CultureInvariant | RegexOptions.NonBacktracking))]),
                StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The file names one edition is read from, in the assembly and in a folder alike.
    /// </summary>
    /// <param name="version">The edition.</param>
    /// <returns>Its four file names.</returns>
    internal static IEnumerable<string> FileNamesOf(Hl7Version version)
        => TableKinds.Select(kind => FileName(SlugByVersion[version], kind));

    private Edition? EditionOf(Hl7Version version)
        => _editions.GetValueOrDefault(version);

    #endregion

    #region Public Interface

    /// <summary>
    /// The environment variable naming a folder to read the tables from in place of the assembly's own.
    /// </summary>
    /// <remarks>
    /// Read by the process, so a worker the API starts inherits it. Nothing sets it today: it exists so that the
    /// embedded tables can be removed and each user point this at the output of their own licensed import.
    /// </remarks>
    public const string DirectoryVariable = "SYNAPTICLENS_HL7_TABLES_PATH";

    /// <summary>
    /// The set this process reads: the folder <see cref="DirectoryVariable"/> names, or the assembly's own.
    /// </summary>
    public static Hl7Definitions Default
        => DefaultSet.Value;

    /// <summary>
    /// A set holding no edition, against which every rule that reads the tables falls silent.
    /// </summary>
    public static Hl7Definitions Empty { get; } = new(FrozenDictionary<Hl7Version, Edition>.Empty);

    /// <summary>
    /// The tables from <paramref name="configured"/>, or from the assembly where nothing is configured.
    /// </summary>
    /// <remarks>
    /// <strong>A configured folder replaces the assembly's tables outright</strong>, edition by edition included:
    /// an edition the folder lacks is absent rather than served from the assembly, so what a verdict was checked
    /// against has one source. A folder holding nothing loads with every edition absent — that is the state of a
    /// user with no licensed copy once the embedded tables are gone — but a folder that does not exist is refused,
    /// because an explicit setting that quietly falls back looks healthy and is not what was asked for.
    /// </remarks>
    /// <param name="configured">A folder holding the tables under their own file names; blank for the assembly.</param>
    /// <param name="fileSystem">Where <paramref name="configured"/> is read from.</param>
    /// <returns>The tables.</returns>
    /// <exception cref="DirectoryNotFoundException"><paramref name="configured"/> names no folder.</exception>
    /// <exception cref="InvalidOperationException">An edition's files are present only in part.</exception>
    public static Hl7Definitions Resolve(string? configured, IFileSystem fileSystem)
    {
        if (string.IsNullOrWhiteSpace(configured))
        {
            Assembly assembly = typeof(Hl7Definitions).Assembly;
            return Load(
                file => assembly.GetManifestResourceStream(Prefix + file) is Stream stream ? new StreamReader(stream) : null,
                "this assembly's resources");
        }

        if (!fileSystem.Directory.Exists(configured))
        {
            throw new DirectoryNotFoundException(
                $"{DirectoryVariable} names '{configured}', which is not a folder.");
        }

        return Load(
            file => fileSystem.Path.Combine(configured, file) is string path && fileSystem.File.Exists(path)
                ? new StreamReader(fileSystem.File.OpenRead(path))
                : null,
            $"'{configured}'");
    }

    /// <summary>
    /// Whether this set holds <paramref name="version"/>'s tables.
    /// </summary>
    /// <remarks>
    /// The question a rule asks before reading them. Every other query here already answers "not claimed" for an
    /// absent edition, but a rule needing the complete list of something — every segment the edition defines —
    /// would read that as "nothing is defined" and report everything.
    /// </remarks>
    /// <param name="version">The edition.</param>
    /// <returns>True where its tables are loaded.</returns>
    public bool HasEdition(Hl7Version version)
        => _editions.ContainsKey(version);

    /// <summary>
    /// The message structure <paramref name="version"/> states for <paramref name="messageType"/>, or null.
    /// </summary>
    /// <remarks>
    /// Keyed by <c>CODE^EVENT</c> exactly as Table 0354 inverts to, so the caller reduces a fully qualified
    /// MSH-9 first. Null means the edition's table does not carry the pairing — an unknown or locally defined
    /// type, which is not second-guessed.
    /// </remarks>
    /// <param name="version">The HL7 version whose table to read.</param>
    /// <param name="messageType">A <c>CODE^EVENT</c> key, matched case-insensitively.</param>
    /// <returns>The structure code, or null.</returns>
    public string? MessageStructure(Hl7Version version, string messageType)
        => EditionOf(version)?.Structures.GetValueOrDefault(messageType);

    /// <summary>
    /// How many <c>CODE^EVENT</c> pairings <paramref name="version"/>'s table carries.
    /// </summary>
    /// <param name="version">The HL7 version whose table to read.</param>
    /// <returns>The count.</returns>
    public int MessageStructureCount(Hl7Version version)
        => EditionOf(version)?.Structures.Count ?? 0;

    /// <summary>
    /// The values <paramref name="version"/> permits in HL7 table <paramref name="table"/>, or null.
    /// </summary>
    /// <remarks>
    /// Null means the edition's chapters state no values for that number — a user-defined table, or one the
    /// import could not read cleanly and therefore refused. Both are <em>not claimed</em>: a caller must fall
    /// silent rather than treat an empty answer as "no value is permitted". The values themselves are matched
    /// case-sensitively, as HL7 states them.
    /// </remarks>
    /// <param name="version">The HL7 version whose tables to read.</param>
    /// <param name="table">A four-digit table number, e.g. <c>0155</c>.</param>
    /// <returns>The permitted values, or null.</returns>
    public Hl7CodeTable? CodeTable(Hl7Version version, string table)
        => EditionOf(version)?.Codes.GetValueOrDefault(table);

    /// <summary>
    /// How many HL7-defined code tables <paramref name="version"/> carries.
    /// </summary>
    /// <param name="version">The HL7 version whose tables to read.</param>
    /// <returns>The count.</returns>
    public int CodeTableCount(Hl7Version version)
        => EditionOf(version)?.Codes.Count ?? 0;

    /// <summary>
    /// The segments <paramref name="version"/> defines, by id.
    /// </summary>
    /// <param name="version">The HL7 version whose tables to read.</param>
    /// <returns>The segment ids.</returns>
    public IReadOnlyCollection<string> SegmentIds(Hl7Version version)
        => EditionOf(version)?.Segments.Keys ?? [];

    /// <summary>
    /// The definition of <paramref name="segmentId"/>, or null where <paramref name="version"/> does not define it.
    /// </summary>
    /// <param name="version">The HL7 version whose tables to read.</param>
    /// <param name="segmentId">A segment id, matched case-insensitively.</param>
    /// <returns>The segment's definition, or null.</returns>
    public Hl7SegmentDefinition? Segment(Hl7Version version, string segmentId)
        => EditionOf(version)?.Segments.GetValueOrDefault(segmentId);

    /// <summary>
    /// The definition of one field, or null where either the segment or the position is unknown.
    /// </summary>
    /// <param name="version">The HL7 version whose tables to read.</param>
    /// <param name="segmentId">A segment id, matched case-insensitively.</param>
    /// <param name="position">The 1-based field position.</param>
    /// <returns>The field's definition, or null.</returns>
    public Hl7ElementDefinition? Field(Hl7Version version, string segmentId, int position)
        => Segment(version, segmentId)?.Fields.GetValueOrDefault(position);

    /// <summary>
    /// The definition of one component of a data type, or null where either is unknown.
    /// </summary>
    /// <param name="version">The HL7 version whose tables to read.</param>
    /// <param name="datatypeId">A data type id, e.g. <c>XAD</c>, matched case-insensitively.</param>
    /// <param name="position">The 1-based component position.</param>
    /// <returns>The component's definition, or null.</returns>
    public Hl7ElementDefinition? Component(Hl7Version version, string datatypeId, int position)
        => EditionOf(version)?.Datatypes.GetValueOrDefault(datatypeId)?.GetValueOrDefault(position);

    /// <summary>
    /// Whether <paramref name="segmentId"/> is a segment <paramref name="version"/> defines.
    /// </summary>
    /// <remarks>
    /// The question Z-segment handling turns on. HL7 reserves ids beginning with <c>Z</c> for local use, so a
    /// message carrying one is conformant — but telling a local segment from a misspelt standard one needs the
    /// complete standard list, which <see cref="Hl7Segments"/> only partially holds. False for an absent
    /// edition, which is why a caller asks <see cref="HasEdition"/> first.
    /// </remarks>
    /// <param name="version">The HL7 version whose tables to read.</param>
    /// <param name="segmentId">A segment id, matched case-insensitively.</param>
    /// <returns>True where that version defines it.</returns>
    public bool IsStandardSegment(Hl7Version version, string segmentId)
        => EditionOf(version)?.Segments.ContainsKey(segmentId) ?? false;

    #endregion
}

/// <summary>
/// One segment as the standard defines it: its id and its fields by position.
/// </summary>
/// <remarks>
/// <b>Deliberately not the segment's published name or the section defining it.</b> Both were extracted and
/// carried here until nothing turned out to read them — see <c>standards/README.md</c>, which explains why
/// "imported and unused" is the wrong side of the line to sit on for material this project may implement but
/// not incorporate.
/// </remarks>
/// <param name="Id">The three-character segment id.</param>
/// <param name="Fields">The fields, keyed by their 1-based position.</param>
public sealed record Hl7SegmentDefinition(
    string Id,
    IReadOnlyDictionary<int, Hl7ElementDefinition> Fields);
