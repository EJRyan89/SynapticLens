using System.IO.Abstractions.TestingHelpers;
using SynapticLens.Core.Refusals;

namespace SynapticLens.Api.Tests;

public sealed class MessageLibraryTests
{
    #region Non-Public Data Members

    private readonly MockFileSystem _fileSystem = new();
    private readonly MessageLibrary _library;
    private readonly string _dir;
    private readonly LocalUserPath _folder;

    #endregion

    #region Public Interface

    public MessageLibraryTests()
    {
        _library = new MessageLibrary(_fileSystem);
        _dir = _fileSystem.Path.Combine(_fileSystem.Path.GetTempPath(), "library");
        _folder = LocalUserPath.From(_dir)!;
    }

    #endregion

    #region Test Methods

    [Fact]
    public void SaveWritesFileAndReturnsPath()
    {
        string path = _library.Save(_folder, "msg", "MSH|^~\\&|A|B");
        Assert.True(_fileSystem.File.Exists(path));
        Assert.Equal("MSH|^~\\&|A|B", _fileSystem.File.ReadAllText(path));
    }

    [Fact]
    public void SaveForcesHl7Extension()
        => Assert.EndsWith(".hl7", _library.Save(_folder, "noext", "x"));

    /// <summary>
    /// A name already carrying one of the library's own extensions is kept, not doubled.
    /// </summary>
    [Theory]
    [InlineData("export.txt")]
    [InlineData("export.msg")]
    [InlineData("EXPORT.TXT")]
    public void SaveKeepsANameThatIsAlreadyALibraryFile(string name)
        => Assert.Equal(name, _fileSystem.Path.GetFileName(_library.Save(_folder, name, "x")));

    [Fact]
    public void SaveGivesAnyOtherExtensionAnHl7One()
        => Assert.Equal("notes.json.hl7", _fileSystem.Path.GetFileName(_library.Save(_folder, "notes.json", "x")));

    [Fact]
    public void SaveStripsPathSegments()
    {
        // A traversal attempt collapses to its leaf name inside dir — it cannot escape.
        string path = _library.Save(_folder, "../../evil", "x");
        Assert.Equal(_dir, _fileSystem.Path.GetDirectoryName(path));
        Assert.Equal("evil.hl7", _fileSystem.Path.GetFileName(path));
    }

    [Fact]
    public void SaveBlankDirIsRefusedByName()
    {
        InvalidRequestRefusal refusal = Assert.Throws<InvalidRequestRefusal>(() => _library.Save(LocalUserPath.From("   "), "n", "x"));
        Assert.Equal("LibraryDirRequired", refusal.Kind);
        Assert.Empty(refusal.Parameters);
    }

    /// <summary>
    /// A name that is blank, or that is nothing once reduced to its leaf, names no file — refused by name rather
    /// than written as a bare <c>.hl7</c> or answered with an argument guard the host turns into an empty 500.
    /// </summary>
    [Theory]
    [InlineData("   ")]
    [InlineData("")]
    [InlineData("sub/")]
    public void SaveANameThatNamesNoFileIsRefusedByName(string fileName)
    {
        InvalidRequestRefusal refusal = Assert.Throws<InvalidRequestRefusal>(() => _library.Save(_folder, fileName, "x"));
        Assert.Equal("LibraryFileNameRequired", refusal.Kind);
        Assert.Equal("Enter a file name to save under.", refusal.Message);
        Assert.Empty(_fileSystem.AllFiles);
    }

    /// <summary>
    /// The folder lists every HL7 file kind, sorted by name, and nothing else.
    /// </summary>
    /// <remarks>
    /// <c>.txt</c> and <c>.msg</c> are how HL7 exports are commonly named — the NIST reference messages under
    /// <c>standards/</c> are <c>.txt</c> — so a folder listing only <c>.hl7</c> hides the files a user most expects to
    /// find there. The <c>.json</c> file is the half that keeps the filter a filter.
    /// </remarks>
    [Fact]
    public void ListReturnsLibraryFilesSortedAndExcludesOthers()
    {
        _library.Save(_folder, "b", "1");
        _library.Save(_folder, "a", "2");
        _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(_dir, "c.txt"), "x");
        _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(_dir, "D.MSG"), "x");
        _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(_dir, "ignore.json"), "x");
        _fileSystem.File.WriteAllText(_fileSystem.Path.Combine(_dir, "noextension"), "x");
        Assert.Equal(["a.hl7", "b.hl7", "c.txt", "D.MSG"], _library.List(_folder).Select(f => f.FileName));
    }

    [Fact]
    public void ListReportsTheSizeOfEachEntry()
    {
        // List surfaces each file's length and timestamp to the UI; this checks the reported size is the file's
        // own rather than, say, a default.
        _library.Save(_folder, "sized", "MSH|^~\\&");

        Assert.Equal(8, Assert.Single(_library.List(_folder)).SizeBytes);
    }

    /// <summary>
    /// A folder that is not there is refused by name, with its path — never listed as empty.
    /// </summary>
    /// <remarks>
    /// A renamed folder, or a share that went offline, read as "no files in this folder" while it was listed as
    /// empty: true of nothing, and the one wording that sends a user looking for files rather than for the folder.
    /// </remarks>
    [Fact]
    public void ListMissingDirIsRefusedWithItsPath()
    {
        string missing = _fileSystem.Path.Combine(_dir, "does-not-exist");

        NotFoundRefusal refusal = Assert.Throws<NotFoundRefusal>(() => _library.List(LocalUserPath.From(missing)));

        Assert.Equal("LibraryDirNotFound", refusal.Kind);
        Assert.Equal(missing, refusal.Parameters["path"]);
    }

    /// <summary>
    /// No folder at all is still an empty list: it means none is configured, which is not a failure.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ListBlankDirIsEmpty(string? dir)
        => Assert.Empty(_library.List(LocalUserPath.From(dir)));

    [Fact]
    public void DeleteRemovesExistingHl7File()
    {
        string path = _library.Save(_folder, "gone", "x");
        Assert.True(_library.Delete(_folder, "gone.hl7"));
        Assert.False(_fileSystem.File.Exists(path));
    }

    /// <summary>
    /// Anything the folder lists can be deleted from it, so a listed row never lacks the control its neighbours have.
    /// </summary>
    [Fact]
    public void DeleteRemovesALibraryFileOfAnyListedKind()
    {
        _fileSystem.Directory.CreateDirectory(_dir);
        string txt = _fileSystem.Path.Combine(_dir, "sample.txt");
        _fileSystem.File.WriteAllText(txt, "x");
        Assert.True(_library.Delete(_folder, "sample.txt"));
        Assert.False(_fileSystem.File.Exists(txt));
    }

    [Fact]
    public void DeleteRejectsAFileTheLibraryDoesNotList()
    {
        _fileSystem.Directory.CreateDirectory(_dir);
        string json = _fileSystem.Path.Combine(_dir, "keep.json");
        _fileSystem.File.WriteAllText(json, "x");
        Assert.False(_library.Delete(_folder, "keep.json"));
        Assert.True(_fileSystem.File.Exists(json));
    }

    /// <summary>
    /// A traversal in the file name collapses to its leaf, so a delete cannot reach outside the folder.
    /// </summary>
    /// <remarks>
    /// The half of the pair that was missing: <see cref="MessageLibrary.Save"/> has always reduced its file name
    /// to a leaf, while <c>Delete</c> took a whole path and checked only that it ended <c>.hl7</c> and existed —
    /// so any <c>.hl7</c> file on the machine was reachable, and the caller supplying that path is a request
    /// parameter. Written as the mirror of <c>SaveStripsPathSegments</c> deliberately: the two are one
    /// capability, and testing them the same way is what stops them diverging again.
    /// </remarks>
    [Fact]
    public void DeleteStripsPathSegments()
    {
        string outside = _fileSystem.Path.Combine(_fileSystem.Path.GetTempPath(), "outside.hl7");
        _fileSystem.Directory.CreateDirectory(_fileSystem.Path.GetTempPath());
        _fileSystem.File.WriteAllText(outside, "keep me");
        _fileSystem.Directory.CreateDirectory(_dir);

        Assert.False(_library.Delete(_folder, "../outside.hl7"));
        Assert.True(_fileSystem.File.Exists(outside));
    }

    /// <summary>
    /// An absolute path in the file name is reduced the same way.
    /// </summary>
    /// <remarks>
    /// Separate from the traversal case because it fails differently: <c>Path.Combine</c> <em>discards</em> the
    /// directory when its second argument is rooted, so a rooted name would reach the target even though the
    /// combine looks like it confines it. Only the leaf reduction stops that, and only a rooted fixture proves
    /// the reduction is what is doing the work.
    /// </remarks>
    [Fact]
    public void DeleteRejectsARootedFileName()
    {
        string outside = _fileSystem.Path.Combine(_fileSystem.Path.GetTempPath(), "rooted.hl7");
        _fileSystem.Directory.CreateDirectory(_fileSystem.Path.GetTempPath());
        _fileSystem.File.WriteAllText(outside, "keep me");
        _fileSystem.Directory.CreateDirectory(_dir);

        Assert.False(_library.Delete(_folder, outside));
        Assert.True(_fileSystem.File.Exists(outside));
    }

    [Fact]
    public void DeleteBlankDirOrNameIsRefused()
    {
        Assert.False(_library.Delete(LocalUserPath.From("   "), "x.hl7"));
        Assert.False(_library.Delete(_folder, "   "));
    }

    #endregion
}
