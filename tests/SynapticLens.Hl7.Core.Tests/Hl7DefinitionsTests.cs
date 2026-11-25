using System.Globalization;
using System.Text.RegularExpressions;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// The imported HL7 v2.5.1 tables, and the lookups over them.
/// </summary>
/// <remarks>
/// Two kinds of test here, deliberately kept apart. The first reads values <em>from the standard</em> and
/// asserts the resource carries them — those literals were transcribed from the published attribute tables and
/// are the only check that the import is *correct* rather than merely well-formed. The second re-asserts the
/// structural invariants the importer enforces, against the committed artefact, so a hand-edit of a generated
/// file fails here rather than reaching the validator.
/// <para>
/// The reader under both is shared with the MDC term set, and its failure paths are pinned beside it in
/// <see cref="EmbeddedJsonLinesTests"/>.
/// </para>
/// </remarks>
public class Hl7DefinitionsTests
{
    #region Test Methods

    /// <summary>
    /// Field attributes match the standard's own table, for a spread of shapes.
    /// </summary>
    /// <remarks>
    /// Independent literals, read from v2.5.1 §3.4.2 and §2.15.9 rather than from the resource — a test built
    /// from the generated file would agree with whatever the importer produced, including its mistakes.
    /// </remarks>
    [Theory]
    [InlineData("PID", 3, 250, "CX", "R", true, null)]     // repeating identifier list
    [InlineData("PID", 5, 250, "XPN", "R", true, null)]    // repeating name
    [InlineData("PID", 8, 1, "IS", "O", false, "0001")]    // table-bound, length 1
    [InlineData("PID", 7, 26, "TS", "O", false, null)]     // date of birth is TS in 2.5.1, not DTM
    [InlineData("MSH", 10, 20, "ST", "R", false, null)]    // the length the Field-Length rule has always used
    [InlineData("MSH", 9, 15, "MSG", "R", false, null)]    // message type
    // 9999, not 99999 — checked against §7.4.2 after this literal was first written wrong. The observation
    // value is the one field whose type is literally "varies", so it is worth a row of its own.
    [InlineData("OBX", 5, 9999, "varies", "C", true, null)]
    public void AFieldCarriesTheAttributesTheStandardStates(
        string segment, int position, int expectedLength, string expectedType, string expectedOptionality,
        bool expectedRepeats, string? expectedTable)
    {
        Hl7ElementDefinition field = Assert.IsType<Hl7ElementDefinition>(Hl7Definitions.Default.Field(Hl7Version.V251, segment, position));

        Assert.Equal(expectedLength, field.MaxLength);
        Assert.Equal(expectedType, field.DataType);
        Assert.Equal(expectedOptionality, field.Optionality);
        Assert.Equal(expectedRepeats, field.Repeats);
        Assert.Equal(expectedTable, field.Table);
    }

    [Theory]
    [InlineData("XAD", 1, "SAD", "Street Address")]
    [InlineData("XAD", 3, "ST", "City")]
    [InlineData("XPN", 1, "FN", "Family Name")]
    public void AComponentCarriesTheAttributesTheStandardStates(
        string datatype, int position, string expectedType, string expectedName)
    {
        Hl7ElementDefinition component =
            Assert.IsType<Hl7ElementDefinition>(Hl7Definitions.Default.Component(Hl7Version.V251, datatype, position));

        Assert.Equal(expectedType, component.DataType);
        Assert.Equal(expectedName, component.Name);
    }

    /// <summary>
    /// A position the standard reserves is present and carries nothing.
    /// </summary>
    /// <remarks>
    /// <c>OBX-20</c> to <c>OBX-22</c> read "Reserved for harmonization with V2.6" — no length, type or
    /// optionality. They are kept so positions stay contiguous; dropping them would put OBX-23 at 20 and every
    /// length check past that point on the wrong field.
    /// </remarks>
    [Theory]
    [InlineData(20)]
    [InlineData(21)]
    [InlineData(22)]
    public void AReservedPositionIsPresentButClaimsNothing(int position)
    {
        Hl7ElementDefinition field = Assert.IsType<Hl7ElementDefinition>(Hl7Definitions.Default.Field(Hl7Version.V251, "OBX", position));

        Assert.True(field.Reserved);
        Assert.Null(field.MaxLength);
        Assert.Null(field.DataType);
    }

    /// <summary>
    /// The two editions answer differently for the same field, and neither falls back to the other.
    /// </summary>
    /// <remarks>
    /// This is the assertion the whole version-keying exists for. <c>OBX-2</c> (Value Type) is two characters in
    /// v2.5.1 and three in v2.6 — the field that made a length rule built on v2.5.1 report eight of the IHE
    /// publishers' own v2.6 reference messages. Literals from each standard, so a lookup quietly serving one
    /// edition's table for the other fails here rather than in a verdict.
    /// </remarks>
    [Fact]
    public void EachVersionAnswersFromItsOwnTables()
    {
        Assert.Equal(2, Hl7Definitions.Default.Field(Hl7Version.V251, "OBX", 2)!.MaxLength);
        Assert.Equal(3, Hl7Definitions.Default.Field(Hl7Version.V26, "OBX", 2)!.MaxLength);

        // And v2.6 knows segments v2.5.1 never had: eClaims and Materials Management are new chapters.
        Assert.False(Hl7Definitions.Default.IsStandardSegment(Hl7Version.V251, "IVC"));
        Assert.True(Hl7Definitions.Default.IsStandardSegment(Hl7Version.V26, "IVC"));
    }

    /// <summary>
    /// v2.6 attributes, read from that standard rather than from the resource.
    /// </summary>
    [Theory]
    [InlineData("MSH", 10, 199, "ST", "R")]  // widened from 20 in v2.5.1 — the length rule's own field
    [InlineData("PID", 7, 24, "DTM", "O")]   // retyped from the composite TS
    [InlineData("PID", 8, 1, "IS", "O")]
    public void AV26FieldCarriesTheAttributesThatStandardStates(
        string segment, int position, int expectedLength, string expectedType, string expectedOptionality)
    {
        Hl7ElementDefinition field =
            Assert.IsType<Hl7ElementDefinition>(Hl7Definitions.Default.Field(Hl7Version.V26, segment, position));

        Assert.Equal(expectedLength, field.MaxLength);
        Assert.Equal(expectedType, field.DataType);
        Assert.Equal(expectedOptionality, field.Optionality);
    }

    [Fact]
    public void AnUnknownSegmentOrPositionIsNullRatherThanADefault()
    {
        // Null is "not claimed". A zero-length or empty-typed default would let a rule reach a verdict about a
        // field the standard never described.
        Assert.Null(Hl7Definitions.Default.Field(Hl7Version.V251, "ZZZ", 1));
        Assert.Null(Hl7Definitions.Default.Field(Hl7Version.V251, "PID", 999));
        Assert.Null(Hl7Definitions.Default.Component(Hl7Version.V251, "ZZZ", 1));
        Assert.Null(Hl7Definitions.Default.Segment(Hl7Version.V251, "ZZZ"));
    }

    [Fact]
    public void SegmentLookupIsCaseInsensitiveLikeEveryOtherHl7Lookup()
        => Assert.NotNull(Hl7Definitions.Default.Field(Hl7Version.V251, "pid", 3));

    /// <summary>
    /// The question Z-segment handling turns on, and the reason the whole table set was imported.
    /// </summary>
    [Fact]
    public void AStandardSegmentIsKnownAndALocalOneIsNot()
    {
        Assert.True(Hl7Definitions.Default.IsStandardSegment(Hl7Version.V251, "PID"));
        Assert.True(Hl7Definitions.Default.IsStandardSegment(Hl7Version.V251, "NTE"));
        Assert.True(Hl7Definitions.Default.IsStandardSegment(Hl7Version.V251, "SFT"));
        // Hl7Segments knows a dozen ids; the point of the import is that this knows the other 130-odd.
        Assert.True(Hl7Definitions.Default.IsStandardSegment(Hl7Version.V251, "RXA"));
        Assert.False(Hl7Definitions.Default.IsStandardSegment(Hl7Version.V251, "ZPD"));
    }

    /// <summary>
    /// Every field position is contiguous from 1, in the committed resource.
    /// </summary>
    /// <remarks>
    /// The importer refuses to write a gappy table, so this cannot fail from a bad import — it fails if the
    /// generated file is hand-edited, which the provenance forbids and nothing else would catch. A gap matters
    /// because callers index by position: a missing 20 silently shifts every field after it.
    /// </remarks>
    [Fact]
    public void EverySegmentsFieldsAreContiguousFromOne()
    {
        List<string> broken = [];
        foreach (string id in Hl7Definitions.Default.SegmentIds(Hl7Version.V251))
        {
            IReadOnlyDictionary<int, Hl7ElementDefinition> fields = Hl7Definitions.Default.Segment(Hl7Version.V251, id)!.Fields;
            if (fields.Count == 0)
            {
                continue;
            }

            int max = fields.Keys.Max();
            if (fields.Count != max || Enumerable.Range(1, max).Any(p => !fields.ContainsKey(p)))
            {
                broken.Add(id);
            }
        }

        Assert.Empty(broken);
    }

    [Fact]
    public void TheImportCoversTheSegmentsTheRestOfThisLibraryNames()
    {
        // Whatever else the import missed, it must know every segment this codebase already reasons about —
        // otherwise a rule built on it would be silently partial exactly where the project cares most.
        string[] used =
        [
            Hl7Segments.Msh, Hl7Segments.Msa, Hl7Segments.Sft, Hl7Segments.Pd1, Hl7Segments.Evn,
            Hl7Segments.Pid, Hl7Segments.Pv1, Hl7Segments.Mrg, Hl7Segments.Orc, Hl7Segments.Obr,
            Hl7Segments.Obx, Hl7Segments.Txa, Hl7Segments.Qpd, Hl7Segments.Rcp,
        ];

        Assert.DoesNotContain(used, id => !Hl7Definitions.Default.IsStandardSegment(Hl7Version.V251, id));
    }

    /// <summary>
    /// A small, well-known code table reads exactly, in both editions.
    /// </summary>
    /// <remarks>
    /// Independent literals again: HL7 Table 0155 (Accept/Application Acknowledgment Conditions) states four
    /// values and both editions state the same four. Order is not asserted — the resource keeps the table's own
    /// order, and nothing reads it.
    /// </remarks>
    [Theory]
    [InlineData(Hl7Version.V251)]
    [InlineData(Hl7Version.V26)]
    public void AWellKnownCodeTableReadsExactly(Hl7Version version)
        => Assert.Equal(
            ["AL", "ER", "NE", "SU"],
            Hl7Definitions.Default.CodeTable(version, "0155")!.Codes.OrderBy(c => c, StringComparer.Ordinal));

    /// <summary>
    /// The two editions disagree about Table 0125, and each is served its own answer.
    /// </summary>
    /// <remarks>
    /// v2.5.1 lists <c>TS</c> as an observation value type and v2.6 replaced it with <c>DTM</c>. Pinned here as
    /// well as in the rule's own conformance test because it is the concrete evidence that keeping both editions
    /// is not redundancy — one table answering for the other would be wrong in both directions.
    /// </remarks>
    [Fact]
    public void TheEditionsAnswerDifferentlyWhereTheyDiffer()
    {
        IReadOnlySet<string> older = Hl7Definitions.Default.CodeTable(Hl7Version.V251, "0125")!.Codes;
        IReadOnlySet<string> newer = Hl7Definitions.Default.CodeTable(Hl7Version.V26, "0125")!.Codes;

        Assert.Contains("TS", older);
        Assert.DoesNotContain("TS", newer);
        Assert.Contains("DTM", newer);
        Assert.DoesNotContain("DTM", older);
    }

    /// <summary>
    /// A number no chapter states values for is absent rather than empty.
    /// </summary>
    /// <remarks>
    /// Table 0399 (Country Code) is HL7-defined but deferred to ISO 3166 rather than listed, so there is nothing
    /// to carry. Null is the answer a rule must stand down on; an empty set would read as "no value is
    /// permitted" and report every message.
    /// </remarks>
    [Theory]
    [InlineData(Hl7Version.V251)]
    [InlineData(Hl7Version.V26)]
    public void ATableTheChaptersDoNotStateIsAbsentRatherThanEmpty(Hl7Version version)
    {
        Assert.Null(Hl7Definitions.Default.CodeTable(version, "0399"));
        Assert.DoesNotContain(
            Hl7Definitions.Default.SegmentIds(version)
                .SelectMany(id => Hl7Definitions.Default.Segment(version, id)!.Fields.Values)
                .Select(field => field.Table is string table ? Hl7Definitions.Default.CodeTable(version, table) : null),
            carried => carried is not null && carried.Codes.Count == 0 && carried.Patterns.Count == 0);
    }

    /// <summary>
    /// Every code table carried is one an <c>ID</c>-typed field draws on, never a user-defined one.
    /// </summary>
    /// <remarks>
    /// The invariant <see cref="ValidationRules.FieldCode"/>'s scope rests on, and it holds because the import
    /// reads only <c>HL7 Table</c> headings — <c>IS</c> is by construction the type for a <c>User-defined
    /// Table</c>, whose values are the site's to choose. Asserted rather than assumed: the rule's own
    /// <c>ID</c> test can never be made to fail while this holds, so without it nothing would notice an import
    /// that started carrying user-defined tables and a rule that then reported conformant site codes.
    /// </remarks>
    [Theory]
    [InlineData(Hl7Version.V251)]
    [InlineData(Hl7Version.V26)]
    public void NoCarriedTableIsOneAUserDefinedFieldDrawsOn(Hl7Version version)
    {
        List<string> siteDefined =
        [
            .. from id in Hl7Definitions.Default.SegmentIds(version)
               from field in Hl7Definitions.Default.Segment(version, id)!.Fields.Values
               where field.DataType == "IS"
                   && field.Table is string table
                   && Hl7Definitions.Default.CodeTable(version, table) is not null
               select $"{id}-{field.Position} → {field.Table}",
        ];

        Assert.Empty(siteDefined);
    }

    /// <summary>
    /// A table stating a range permits what the range stands for, not the text of the range itself.
    /// </summary>
    /// <remarks>
    /// HL7 Table 0396 writes <c>99zzz or L</c> for a local coding system, <c>ISOnnnn</c> for an ISO one and
    /// <c>HL7nnnn</c> for an HL7 table. Held as literals the table permits three strings nobody sends, and
    /// reports every sender of the codes they stand for. Expectations are independent literals: <c>99ABC</c> is
    /// the shape §2.16.4 describes and <c>9ABC</c> is one character short of it.
    /// </remarks>
    [Theory]
    [InlineData("L", true)]
    [InlineData("99ABC", true)]
    [InlineData("ISO639", true)]
    [InlineData("HL70396", true)]
    [InlineData("X12DE738", true)]
    [InlineData("9ABC", false)]
    [InlineData("99zzz or L", false)]
    public void ATableStatingARangePermitsWhatItStandsFor(string value, bool expected)
        => Assert.Equal(expected, Hl7Definitions.Default.CodeTable(Hl7Version.V26, "0396")!.Permits(value));

    /// <summary>
    /// A row stating several codes carries each of them, and not the row.
    /// </summary>
    /// <remarks>
    /// HL7 Table 0301 (Universal ID Type) reserves <c>L</c>, <c>M</c> and <c>N</c> for locally defined schemes on
    /// a single row written <c>L,M,N</c>. Held as the row, the table permits a string nobody sends and reports
    /// every local scheme. <c>EUI-64</c> is the value the IHE PCD profiles add in a value set of their own; HL7's
    /// table lists it in neither edition. Expectations are independent literals.
    /// </remarks>
    [Theory]
    [InlineData(Hl7Version.V251, "ISO", true)]
    [InlineData(Hl7Version.V251, "L", true)]
    [InlineData(Hl7Version.V251, "N", true)]
    [InlineData(Hl7Version.V251, "EUI-64", false)]
    [InlineData(Hl7Version.V251, "L,M,N", false)]
    [InlineData(Hl7Version.V26, "DNS", true)]
    [InlineData(Hl7Version.V26, "M", true)]
    [InlineData(Hl7Version.V26, "x400", true)]
    [InlineData(Hl7Version.V26, "EUI-64", false)]
    [InlineData(Hl7Version.V26, "L,M,N", false)]
    public void ARowStatingSeveralCodesCarriesEachOfThem(Hl7Version version, string value, bool expected)
        => Assert.Equal(expected, Hl7Definitions.Default.CodeTable(version, "0301")!.Permits(value));

    /// <summary>
    /// A table whose codes are symbols is carried with them, exactly.
    /// </summary>
    /// <remarks>
    /// Table 0505 (Cyclic Entry/Exit Indicator) states two codes, <c>#</c> for the last service request in a
    /// cyclic group and <c>*</c> for the first; Table 0523 (Computation Type) states <c>%</c> for a percent change
    /// and <c>a</c> for an absolute one. Both editions state the same. Compared in ordinal order, since the
    /// resource keeps the table's own order and nothing reads it.
    /// </remarks>
    [Theory]
    [InlineData(Hl7Version.V251, "0505", new[] { "#", "*" })]
    [InlineData(Hl7Version.V26, "0505", new[] { "#", "*" })]
    [InlineData(Hl7Version.V251, "0523", new[] { "%", "a" })]
    [InlineData(Hl7Version.V26, "0523", new[] { "%", "a" })]
    public void ATableOfSymbolsIsCarriedWithThem(Hl7Version version, string table, string[] expected)
        => Assert.Equal(
            expected,
            Hl7Definitions.Default.CodeTable(version, table)!.Codes.OrderBy(c => c, StringComparer.Ordinal));

    /// <summary>
    /// A table whose only row defers to an external vocabulary is not carried at all.
    /// </summary>
    /// <remarks>
    /// Tables 0452, 0453 and 0454 each carry one row reading <c>SUGGESTION</c>, described as levels of the ANSI
    /// ASC X12 Health Care Provider Taxonomy. That is a deferral rather than a code — the same position Table
    /// 0399 (Country Code) is in — and reading it as one is how three tables came to ship holding a single
    /// bogus value each.
    /// </remarks>
    [Theory]
    [InlineData("0452")]
    [InlineData("0453")]
    [InlineData("0454")]
    public void ATableThatDefersToAnExternalVocabularyIsNotCarried(string table)
    {
        Assert.Null(Hl7Definitions.Default.CodeTable(Hl7Version.V251, table));
        Assert.Null(Hl7Definitions.Default.CodeTable(Hl7Version.V26, table));
    }

    /// <summary>
    /// A long table is carried whole rather than truncated where it crosses a page.
    /// </summary>
    /// <remarks>
    /// Table 0396 spans several pages, and because its header row does not repeat while HL7 mirrors its margins,
    /// a reader that takes a page break as the end of a table keeps <b>one</b> value of v2.6's and thirty-five of
    /// v2.5.1's, stopping mid-alphabet at <c>HOT</c>. The floor is well under the real figure so an edition's own
    /// revisions do not fail it, and <c>SNM3</c> is that defect's specific shape — a value HL7 lists well past the
    /// first page break.
    /// </remarks>
    [Theory]
    [InlineData(Hl7Version.V251)]
    [InlineData(Hl7Version.V26)]
    public void ATableSpanningPagesIsCarriedWhole(Hl7Version version)
    {
        Hl7CodeTable table = Hl7Definitions.Default.CodeTable(version, "0396")!;

        Assert.True(table.Codes.Count > 60, $"Table 0396 carries only {table.Codes.Count} values.");
        Assert.Contains("SNM3", table.Codes);
    }

    /// <summary>
    /// Every range a code table states is matched in linear time, with no wall-clock limit — the same decision as
    /// the profiles' format patterns, for the same reason.
    /// </summary>
    /// <remarks>
    /// Table numbers are four digits, so walking every one through the public lookup reaches every table the
    /// edition carries without a second way to enumerate them. The expected options are written out rather than
    /// read from the loader, and the walk must find a pattern so an empty result cannot pass by vacuity.
    /// </remarks>
    [Theory]
    [InlineData(Hl7Version.V251)]
    [InlineData(Hl7Version.V26)]
    public void EveryCodeTablePatternMatchesInLinearTimeWithNoTimeout(Hl7Version version)
    {
        Regex[] patterns =
        [
            .. Enumerable.Range(0, 10_000)
                .Select(n => Hl7Definitions.Default.CodeTable(version, n.ToString("D4", CultureInfo.InvariantCulture)))
                .OfType<Hl7CodeTable>()
                .SelectMany(t => t.Patterns),
        ];

        Assert.NotEmpty(patterns);
        foreach (Regex pattern in patterns)
        {
            Assert.True(
                pattern.Options.HasFlag(RegexOptions.NonBacktracking),
                $"'{pattern}' is compiled with {pattern.Options}");
            Assert.Equal(Regex.InfiniteMatchTimeout, pattern.MatchTimeout);
        }
    }

    #endregion
}
