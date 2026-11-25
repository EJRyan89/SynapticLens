using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Text;
using NSubstitute;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Codecs;
using SynapticLens.Hl7.Core.Models;
using SynapticLens.Hl7.Receiver.Models;
using SynapticLens.Hl7.Receiver.Sinks;

namespace SynapticLens.Hl7.Receiver.Tests;

public class FileSinkTests
{
    #region Non-Public Data Members

    private readonly Hl7Parser _parser = new();

    // A capture path on a file system that exists only in memory: the sink now opens its own files, so the
    // tests hand it somewhere to open them. No disk is touched, and the bytes are still read straight back.
    // Rooted per OS, because MockFileSystem follows the host: on Linux a Windows literal has no folder at all,
    // and a test that makes the folder unusable would then fail to fail.
    private static readonly string CaptureFolder = OperatingSystem.IsWindows() ? @"C:\cap" : "/cap";

    private static readonly string CapturePath = Path.Combine(CaptureFolder, "capture.hl7");
    private const string Oru = "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01|MSG1|P|2.5\rPID|1||X";

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public async Task RawMllpCaptureRoundtripsThroughTheFramer()
    {
        ParsedMessage msg = _parser.Parse(Oru);
        byte[] raw = Encoding.UTF8.GetBytes(Oru);

        MockFileSystem fs = new();
        await using (FileSink sink = new(fs, CapturePath, FileFormat.RawMllp, new CaptureRotation()))
        {
            await sink.OnMessageAsync(msg, raw);
            await sink.OnMessageAsync(msg, raw);
        }

        MllpFrameReader reader = new();
        reader.Append(fs.File.ReadAllBytes(CapturePath));
        Assert.True(reader.TryRead(out byte[] first));
        Assert.True(reader.TryRead(out byte[] second));
        Assert.Equal(Oru, Encoding.UTF8.GetString(first));
        Assert.Equal(Oru, Encoding.UTF8.GetString(second));
    }

    [Fact]
    public async Task NewlineDelimitedCaptureContainsEveryMessage()
    {
        ParsedMessage msg = _parser.Parse(Oru);

        MockFileSystem fs = new();
        await using (FileSink sink = new(fs, CapturePath, FileFormat.NewlineDelimited, new CaptureRotation()))
        {
            for (int i = 0; i < 3; i++)
            {
                await sink.OnMessageAsync(msg, Encoding.UTF8.GetBytes(Oru));
            }
        }

        string[] lines = Encoding.UTF8.GetString(fs.File.ReadAllBytes(CapturePath))
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, lines.Count(l => l.StartsWith(Hl7Segments.Msh, StringComparison.Ordinal)));
    }

    /// <summary>
    /// A capture that cannot be opened fails once, says so, and stops trying.
    /// </summary>
    /// <remarks>
    /// Retrying the open on every message is what made one unusable path a failure per message: each attempt
    /// threw, and each throw became a status push. The first message's exception is the report; after it the
    /// sink is <see cref="CaptureState.Failed"/> and later messages pass through without touching the file
    /// system, as they do once a capture is <see cref="CaptureState.Full"/>.
    /// </remarks>
    [Fact]
    public async Task ACaptureThatCannotBeOpenedLatchesFailedAndStopsTrying()
    {
        ParsedMessage msg = _parser.Parse(Oru);
        MockFileSystem fs = new();
        fs.AddFile(CaptureFolder, new MockFileData("this is a file, not a folder"));

        await using FileSink sink = new(fs, CapturePath, FileFormat.NewlineDelimited, new CaptureRotation());

        await Assert.ThrowsAnyAsync<IOException>(() => sink.OnMessageAsync(msg, Encoding.UTF8.GetBytes(Oru)));
        Assert.Equal(CaptureState.Failed, sink.State);

        for (int i = 0; i < 3; i++)
        {
            await sink.OnMessageAsync(msg, Encoding.UTF8.GetBytes(Oru));
        }

        Assert.Equal(CaptureState.Failed, sink.State);
    }

    /// <summary>
    /// A write that fails — the full-disk case — latches the same way, and lets go of the file it had open.
    /// </summary>
    /// <remarks>
    /// The stream is the real <see cref="FileSystemStream"/> over a read-only <see cref="MemoryStream"/>, so the
    /// write throws for a real reason rather than an arranged one. Releasing it matters because a latched sink
    /// never writes again: holding the handle would keep the file locked against the operator for the rest of
    /// the receiver's life, for nothing.
    /// </remarks>
    [Fact]
    public async Task AFailedWriteLatchesFailedAndReleasesTheFile()
    {
        ParsedMessage msg = _parser.Parse(Oru);
        MemoryStream readOnly = new([], writable: false);
        FileSystemStream stream = Substitute.ForPartsOf<FileSystemStream>(readOnly, CapturePath, false);

        MockFileSystem paths = new();
        IFileSystem fs = Substitute.For<IFileSystem>();
        fs.Path.Returns(paths.Path);
        fs.Directory.Returns(paths.Directory);
        fs.File.Open(CapturePath, FileMode.Create, FileAccess.Write, FileShare.Read).Returns(stream);

        await using FileSink sink = new(fs, CapturePath, FileFormat.NewlineDelimited, new CaptureRotation());

        await Assert.ThrowsAnyAsync<NotSupportedException>(
            () => sink.OnMessageAsync(msg, Encoding.UTF8.GetBytes(Oru)));
        await sink.OnMessageAsync(msg, Encoding.UTF8.GetBytes(Oru));

        Assert.Equal(CaptureState.Failed, sink.State);
        Assert.False(readOnly.CanRead, "the failed capture file is still held open");
        fs.File.ReceivedWithAnyArgs(1).Open(default!, default, default, default);
    }

    #endregion
}
