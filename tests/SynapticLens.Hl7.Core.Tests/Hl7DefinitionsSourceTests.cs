using System.IO.Abstractions.TestingHelpers;
using SynapticLens.Hl7.Core.Models;

namespace SynapticLens.Hl7.Core.Tests;

/// <summary>
/// Where the HL7 tables come from: the assembly, a folder outside it, or nowhere.
/// </summary>
/// <remarks>
/// The seam that lets the extracted tables leave the assembly without a redesign — see the HL7 row in
/// <c>standards/README.md</c>. Every test builds its own set and none touches <see cref="Hl7Definitions.Default"/>,
/// which is resolved once per process from the environment: a test that reconfigured it would change what every
/// other test in the run validates against. The folder is an in-memory one, filled from the assembly's own
/// resources.
/// </remarks>
public class Hl7DefinitionsSourceTests
{
    #region Non-Public Data Members

    private readonly MockFileSystem _fileSystem = new();

    private readonly string _folder;

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// Writes one edition's embedded files into the folder, leaving out any named in <paramref name="except"/>.
    /// </summary>
    private void CopyEdition(Hl7Version version, params string[] except)
    {
        _fileSystem.AddDirectory(_folder);
        foreach (string file in Hl7Definitions.FileNamesOf(version).Where(f => !except.Contains(f)))
        {
            using Stream source = typeof(Hl7Definitions).Assembly
                .GetManifestResourceStream($"SynapticLens.Hl7.Core.Resources.{file}")!;
            using MemoryStream copy = new();
            source.CopyTo(copy);
            _fileSystem.AddFile(_fileSystem.Path.Combine(_folder, file), new MockFileData(copy.ToArray()));
        }
    }

    #endregion

    #region Public Interface

    public Hl7DefinitionsSourceTests()
        => _folder = _fileSystem.Path.Combine(_fileSystem.Path.GetTempPath(), "hl7-tables");

    #endregion

    #region Test Methods

    /// <summary>
    /// With nothing configured, the tables are the ones the assembly carries, and no folder is consulted.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void NothingConfiguredResolvesToTheEmbeddedTables(string? configured)
    {
        Hl7Definitions tables = Hl7Definitions.Resolve(configured, _fileSystem);

        Assert.True(tables.HasEdition(Hl7Version.V251));
        Assert.True(tables.HasEdition(Hl7Version.V26));
    }

    /// <summary>
    /// The file names one edition is read from, written out rather than read from the loader.
    /// </summary>
    [Fact]
    public void AnEditionIsReadFromFourNamedFiles()
        => Assert.Equal(
            ["hl7-v26-codes.jsonl", "hl7-v26-datatypes.jsonl", "hl7-v26-segments.jsonl", "hl7-v26-structures.jsonl"],
            Hl7Definitions.FileNamesOf(Hl7Version.V26).Order(StringComparer.Ordinal));

    /// <summary>
    /// A folder holding the same files answers exactly as the assembly does.
    /// </summary>
    /// <remarks>
    /// The literals are v2.6 facts <see cref="Hl7DefinitionsTests"/> pins against the standard — MSH-10's 199
    /// characters, Table 0354 placing <c>ADT^A31</c> under <c>ADT_A05</c> — so this asserts the folder carries the
    /// standard's answer and not merely the same count of something. The counts are the import's own, written out
    /// from <c>Resources/hl7-v26-tables.provenance.md</c> rather than read from another set, which would agree with
    /// this one even were both empty.
    /// </remarks>
    [Fact]
    public void AFolderHoldingTheTablesAnswersAsTheAssemblyDoes()
    {
        CopyEdition(Hl7Version.V26);

        Hl7Definitions tables = Hl7Definitions.Resolve(_folder, _fileSystem);

        Assert.True(tables.HasEdition(Hl7Version.V26));
        Assert.Equal(199, tables.Field(Hl7Version.V26, "MSH", 10)!.MaxLength);
        Assert.Equal("ADT_A05", tables.MessageStructure(Hl7Version.V26, "ADT^A31"));
        Assert.True(tables.CodeTable(Hl7Version.V26, "0155")!.Permits("AL"));
        Assert.Equal(170, tables.SegmentIds(Hl7Version.V26).Count);
        Assert.Equal(158, tables.CodeTableCount(Hl7Version.V26));
        Assert.Equal(357, tables.MessageStructureCount(Hl7Version.V26));
    }

    /// <summary>
    /// A configured folder replaces the assembly's tables outright rather than adding to them.
    /// </summary>
    /// <remarks>
    /// Holding only v2.6, the folder leaves v2.5.1 absent. Falling back to the assembly for the edition the folder
    /// lacks would make what a verdict was checked against depend on two places at once — and would make removing
    /// the embedded tables a change that quietly alters nothing on a machine that set the variable.
    /// </remarks>
    [Fact]
    public void AConfiguredFolderReplacesTheEmbeddedTablesRatherThanMergingWithThem()
    {
        CopyEdition(Hl7Version.V26);

        Hl7Definitions tables = Hl7Definitions.Resolve(_folder, _fileSystem);

        Assert.False(tables.HasEdition(Hl7Version.V251));
        Assert.Null(tables.Field(Hl7Version.V251, "MSH", 10));
    }

    /// <summary>
    /// An edition with some of its files missing refuses to load, naming what is missing.
    /// </summary>
    /// <remarks>
    /// A half-loaded edition reads as a complete one — segments without their code tables would let
    /// <c>Field-Length</c> run while <c>Field-Code</c> silently stood down — which is the same reason a code table
    /// read only in part is dropped whole. Loud, because the only way to get here is a folder someone filled by hand.
    /// </remarks>
    [Fact]
    public void AnEditionMissingSomeOfItsFilesRefusesToLoad()
    {
        CopyEdition(Hl7Version.V26, except: "hl7-v26-codes.jsonl");

        InvalidOperationException failure =
            Assert.Throws<InvalidOperationException>(() => Hl7Definitions.Resolve(_folder, _fileSystem));

        Assert.Contains("hl7-v26-codes.jsonl", failure.Message, StringComparison.Ordinal);
        Assert.Contains(_folder, failure.Message, StringComparison.Ordinal);
        Assert.Contains("2.6", failure.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A configured folder that does not exist is an error, never a quiet fall back to the assembly.
    /// </summary>
    [Fact]
    public void AConfiguredFolderThatDoesNotExistIsRefused()
    {
        DirectoryNotFoundException failure =
            Assert.Throws<DirectoryNotFoundException>(() => Hl7Definitions.Resolve(_folder, _fileSystem));

        Assert.Contains(_folder, failure.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// With no edition loaded, every query answers "not claimed" rather than throwing.
    /// </summary>
    [Theory]
    [InlineData(Hl7Version.V251)]
    [InlineData(Hl7Version.V26)]
    public void AnAbsentEditionClaimsNothing(Hl7Version version)
    {
        Hl7Definitions tables = Hl7Definitions.Empty;

        Assert.False(tables.HasEdition(version));
        Assert.Null(tables.Field(version, "MSH", 10));
        Assert.Null(tables.Component(version, "XPN", 1));
        Assert.Null(tables.Segment(version, "PID"));
        Assert.Empty(tables.SegmentIds(version));
        Assert.False(tables.IsStandardSegment(version, "PID"));
        Assert.Null(tables.CodeTable(version, "0155"));
        Assert.Equal(0, tables.CodeTableCount(version));
        Assert.Null(tables.MessageStructure(version, "ADT^A31"));
        Assert.Equal(0, tables.MessageStructureCount(version));
    }

    /// <summary>
    /// An empty folder is a legitimate configuration — every edition absent — rather than an error.
    /// </summary>
    /// <remarks>
    /// That is the state a user who has not imported their own copy is in once the embedded tables are removed,
    /// so it must load and leave the rules that need the tables silent.
    /// </remarks>
    [Fact]
    public void AnEmptyFolderLoadsWithEveryEditionAbsent()
    {
        _fileSystem.AddDirectory(_folder);

        Hl7Definitions tables = Hl7Definitions.Resolve(_folder, _fileSystem);

        Assert.False(tables.HasEdition(Hl7Version.V251));
        Assert.False(tables.HasEdition(Hl7Version.V26));
    }

    #endregion
}
