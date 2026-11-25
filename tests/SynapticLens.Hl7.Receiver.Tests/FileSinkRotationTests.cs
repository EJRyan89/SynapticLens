using System.Globalization;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Text;
using SynapticLens.Hl7.Core;
using SynapticLens.Hl7.Core.Models;
using SynapticLens.Hl7.Receiver.Models;
using SynapticLens.Hl7.Receiver.Sinks;

namespace SynapticLens.Hl7.Receiver.Tests;

/// <summary>
/// Bounding a capture: when a new file starts, and which ones survive.
/// </summary>
/// <remarks>
/// Over <see cref="MockFileSystem"/> rather than real files, which keeps the property that made the old
/// stream-injected design worth having — no disk is touched and the captured bytes are still asserted
/// directly — while letting the sink do what rotation actually requires: create files, enumerate siblings and
/// delete the oldest.
/// </remarks>
public class FileSinkRotationTests
{
    #region Non-Public Data Members

    // Rooted per OS rather than written as a literal: MockFileSystem follows the host, so a hardcoded
    // `C:\cap\capture.hl7` is a single odd *filename* on Linux rather than a path, and the folder listing
    // below then matches nothing. Seven tests here failed that way on CI's first Linux run. Deliberately not
    // the real temp folder either: TestsDoNotTouchTheDiskTests bans that API, correctly, since this suite runs
    // entirely on a MockFileSystem and has no business asking the real one anything. (Naming the banned call
    // here, even to disclaim it, trips that scan too — it reads text and does not skip comments.)
    private static readonly string Folder = OperatingSystem.IsWindows() ? @"C:\cap" : "/cap";

    private static readonly string Base = Path.Combine(Folder, "capture.hl7");

    private readonly Hl7Parser _parser = new();

    // ~90 bytes encoded, so a 200-byte cap takes two of them and rolls on the third.
    private const string Oru = "MSH|^~\\&|App|Fac|R|RF|20240101120000||ORU^R01|MSG1|P|2.5\rPID|1||X^^^MRN\rOBR|1";

    #endregion

    #region Non-Public Properties/Methods

    /// <summary>
    /// A file system with nothing in it — not even the capture folder, which the sink creates.
    /// </summary>
    private static MockFileSystem WithCaptureFolder()
        => new();

    /// <summary>
    /// Capture files in the base path's folder, in roll order.
    /// </summary>
    /// <remarks>
    /// Ordered by the index parsed out of the name, <b>not</b> by the name: ordinally
    /// <c>capture-0002.hl7</c> sorts <em>before</em> <c>capture.hl7</c>, because <c>-</c> precedes <c>.</c>. A
    /// name sort here reported the files backwards and made the oversized-message test fail against a sink that
    /// was behaving correctly.
    /// </remarks>
    private static string[] CaptureFiles(IFileSystem fs)
        => [.. fs.Directory.GetFiles(Folder).OrderBy(RollIndexOf)];

    /// <summary>
    /// The 1-based roll index encoded in a capture file's name; the base file is 1.
    /// </summary>
    private static int RollIndexOf(string path)
    {
        string stem = Path.GetFileNameWithoutExtension(path);
        int dash = stem.LastIndexOf('-');
        return dash < 0 ? 1 : int.Parse(stem[(dash + 1)..], CultureInfo.InvariantCulture);
    }

    private async Task WriteAsync(FileSink sink, int count)
    {
        ParsedMessage msg = _parser.Parse(Oru);
        byte[] raw = Encoding.UTF8.GetBytes(Oru);
        for (int i = 0; i < count; i++)
        {
            await sink.OnMessageAsync(msg, raw);
        }
    }

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    /// <summary>
    /// With no size limit the capture is one file, exactly as before rotation existed.
    /// </summary>
    /// <remarks>
    /// The regression guard on the behaviour every existing receiver has. Rotation being *off* is the absence
    /// of a policy rather than a mode of its own, so this is the path that must not have changed.
    /// </remarks>
    [Fact]
    public async Task WithNoSizeLimitEverythingGoesToOneFile()
    {
        MockFileSystem fs = WithCaptureFolder();
        await using (FileSink sink = new(fs, Base, FileFormat.NewlineDelimited, new CaptureRotation()))
        {
            await WriteAsync(sink, 10);
        }

        Assert.Equal([Base], CaptureFiles(fs));
    }

    [Fact]
    public async Task StartsANewFileOnceTheCurrentOneReachesTheLimit()
    {
        MockFileSystem fs = WithCaptureFolder();
        await using (FileSink sink = new(
            fs, Base, FileFormat.NewlineDelimited, new CaptureRotation { MaxFileBytes = 200 }))
        {
            await WriteAsync(sink, 6);
        }

        // Six ~90-byte messages under a 200-byte cap is three files: two messages each.
        Assert.Equal(3, CaptureFiles(fs).Length);
        foreach (string path in CaptureFiles(fs))
        {
            Assert.InRange(fs.FileInfo.New(path).Length, 1, 200);
        }
    }

    /// <summary>
    /// Every message survives a roll, whole and in order.
    /// </summary>
    /// <remarks>
    /// The assertion that matters most: rotation exists to bound disk use, and a capture that bounded it by
    /// losing or truncating messages would be worse than no capture. Counted across all files, because "the
    /// current file holds what it should" is true of a sink that silently drops on roll.
    /// </remarks>
    [Fact]
    public async Task NoMessageIsLostOrSplitAcrossARoll()
    {
        MockFileSystem fs = WithCaptureFolder();
        await using (FileSink sink = new(
            fs, Base, FileFormat.NewlineDelimited, new CaptureRotation { MaxFileBytes = 200 }))
        {
            await WriteAsync(sink, 6);
        }

        int recovered = CaptureFiles(fs)
            .SelectMany(p => Encoding.UTF8.GetString(fs.File.ReadAllBytes(p))
                .Split('\n', StringSplitOptions.RemoveEmptyEntries))
            .Count(line => line == Oru);

        Assert.Equal(6, recovered);
    }

    /// <summary>
    /// A message bigger than the whole limit gets a file to itself rather than being split or dropped.
    /// </summary>
    /// <remarks>
    /// The edge the "roll before writing" rule creates, and it is the deliberate one: the file exceeds the cap
    /// because the alternatives are worse. Splitting produces two files neither of which re-imports; dropping
    /// loses precisely the outsized message somebody is most likely to be hunting.
    /// </remarks>
    [Fact]
    public async Task AMessageLargerThanTheLimitIsWrittenWholeToItsOwnFile()
    {
        MockFileSystem fs = WithCaptureFolder();
        string huge = Oru + new string('X', 500);
        ParsedMessage msg = _parser.Parse(Oru);

        await using (FileSink sink = new(
            fs, Base, FileFormat.NewlineDelimited, new CaptureRotation { MaxFileBytes = 200 }))
        {
            await sink.OnMessageAsync(msg, Encoding.UTF8.GetBytes(huge));
            await sink.OnMessageAsync(msg, Encoding.UTF8.GetBytes(Oru));
        }

        string[] files = CaptureFiles(fs);
        Assert.Equal(2, files.Length);
        Assert.Contains(huge, Encoding.UTF8.GetString(fs.File.ReadAllBytes(files[0])), StringComparison.Ordinal);
    }

    [Fact]
    public async Task DropOldestKeepsOnlyTheMostRecentFiles()
    {
        MockFileSystem fs = WithCaptureFolder();
        await using (FileSink sink = new(fs, Base, FileFormat.NewlineDelimited, new CaptureRotation
        {
            MaxFileBytes = 200,
            MaxFiles = 2,
            WhenFull = WhenCaptureFull.DropOldest,
        }))
        {
            await WriteAsync(sink, 10);
        }

        Assert.Equal(2, CaptureFiles(fs).Length);
    }

    /// <summary>
    /// Dropping the oldest retires the <em>oldest</em>, not whichever file is convenient.
    /// </summary>
    /// <remarks>
    /// A circular buffer that discarded the newest would still hold the right *number* of files and be exactly
    /// backwards, which a count-only assertion passes happily. Distinct content per message is what makes the
    /// direction observable.
    /// </remarks>
    [Fact]
    public async Task DropOldestRetiresTheEarliestMessagesAndKeepsTheLatest()
    {
        MockFileSystem fs = WithCaptureFolder();
        ParsedMessage msg = _parser.Parse(Oru);

        await using (FileSink sink = new(fs, Base, FileFormat.NewlineDelimited, new CaptureRotation
        {
            MaxFileBytes = 1,  // one message per file, so message order is file order
            MaxFiles = 2,
            WhenFull = WhenCaptureFull.DropOldest,
        }))
        {
            for (int i = 0; i < 5; i++)
            {
                await sink.OnMessageAsync(msg, Encoding.UTF8.GetBytes($"MESSAGE-{i}"));
            }
        }

        string kept = string.Concat(CaptureFiles(fs).Select(p => Encoding.UTF8.GetString(fs.File.ReadAllBytes(p))));
        Assert.Contains("MESSAGE-4", kept, StringComparison.Ordinal);
        Assert.Contains("MESSAGE-3", kept, StringComparison.Ordinal);
        Assert.DoesNotContain("MESSAGE-0", kept, StringComparison.Ordinal);
    }

    /// <summary>
    /// Stopping when full preserves what was captured first, and says that it has stopped.
    /// </summary>
    /// <remarks>
    /// The reporting half is the point. A receiver that silently stopped recording looks identical to one still
    /// recording — the same class of quiet failure as an acknowledgement nobody reads — so the state is asserted
    /// alongside the contents rather than the contents alone.
    /// </remarks>
    [Fact]
    public async Task StopCapturingKeepsTheEarliestMessagesAndReportsThatItIsFull()
    {
        MockFileSystem fs = WithCaptureFolder();
        ParsedMessage msg = _parser.Parse(Oru);

        FileSink sink = new(fs, Base, FileFormat.NewlineDelimited, new CaptureRotation
        {
            MaxFileBytes = 1,
            MaxFiles = 2,
            WhenFull = WhenCaptureFull.StopCapturing,
        });

        await using (sink)
        {
            for (int i = 0; i < 5; i++)
            {
                await sink.OnMessageAsync(msg, Encoding.UTF8.GetBytes($"MESSAGE-{i}"));
            }

            Assert.Equal(CaptureState.Full, sink.State);
        }

        string kept = string.Concat(CaptureFiles(fs).Select(p => Encoding.UTF8.GetString(fs.File.ReadAllBytes(p))));
        Assert.Contains("MESSAGE-0", kept, StringComparison.Ordinal);
        Assert.DoesNotContain("MESSAGE-4", kept, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACaptureThatIsStillWritingDoesNotReportItselfFull()
    {
        MockFileSystem fs = WithCaptureFolder();
        await using FileSink sink = new(fs, Base, FileFormat.NewlineDelimited, new CaptureRotation
        {
            MaxFileBytes = 200,
            MaxFiles = 10,
            WhenFull = WhenCaptureFull.StopCapturing,
        });

        await WriteAsync(sink, 4);

        Assert.Equal(CaptureState.Writing, sink.State);
    }

    #endregion
}
